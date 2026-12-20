using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NamespaceRoot.ProductName.Common.Domain;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Exceptions;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Framework.DomainEvents.Handlers;
using NamespaceRoot.ProductName.Framework.Testing;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;

namespace NamespaceRoot.ProductName.Common.Tests.Integration;

/// <summary>
/// Shared real-database checks for <see cref="DbContextBase"/>, the domain event lifecycle phases,
/// error translation, discard clearing, uncommitted disposal, and DI-resolved <see cref="MigrationRunner"/>
/// locking. Each database engine the template supports runs the same fixture.
/// </summary>
internal abstract class RealDbDomainEventPhasesTests
{
    public sealed record Created(IDomainExecutionContext Context, Guid Id) : IDomainEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = Context.TimeProvider.GetUtcNow();
    }

    public sealed class TrackedThing : AggregateRoot<Guid>
    {
        private TrackedThing() { }

        public TrackedThing(IDomainExecutionContext context, string code)
        {
            Id = Guid.NewGuid();
            Code = code;
            Version = Guid.NewGuid();
            AddDomainEvent(new Created(context, Id));
        }

        public string Code { get; private set; } = string.Empty;

        [ConcurrencyCheck]
        public Guid Version { get; private set; }

        public void Touch(IDomainExecutionContext context)
        {
            Version = Guid.NewGuid();
            AddDomainEvent(new Created(context, Id));
        }
    }

    public sealed class RealDbThingsDb(DbContextOptions<RealDbThingsDb> options) : DbContextBase(options)
    {
        public DbSet<TrackedThing> Things => Set<TrackedThing>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TrackedThing>(entity =>
            {
                entity.Ignore(t => t.DomainEvents);
                entity.Property(t => t.Code).HasMaxLength(100);
                entity.HasIndex(t => t.Code).IsUnique();
                entity.Property(t => t.Version).IsConcurrencyToken();
            });
        }
    }

    public sealed class Phases
    {
        public List<string> Seen { get; } = [];
        public List<Exception?> Exceptions { get; } = [];

        public void Clear()
        {
            Seen.Clear();
            Exceptions.Clear();
        }
    }

    public sealed class BeforeSave(Phases phases) : IDomainPreSaveHandler<Created>
    {
        public Task Handle(Created e, CancellationToken ct, object? data = null)
        {
            phases.Seen.Add("pre-save");
            return Task.CompletedTask;
        }
    }

    public sealed class AfterCommit(Phases phases) : IDomainPostCommitHandler<Created>
    {
        public Task Handle(Created e, CancellationToken ct, object? data = null)
        {
            phases.Seen.Add("post-commit");
            return Task.CompletedTask;
        }
    }

    public sealed class OnRollback(Phases phases) : IDomainRollbackHandler<Created>
    {
        public Task HandleRollback(Created e, Exception? exception, CancellationToken ct)
        {
            phases.Seen.Add("rollback");
            phases.Exceptions.Add(exception);
            return Task.CompletedTask;
        }
    }

    public sealed class Writes(RealDbThingsDb db)
    {
        public static readonly IDomainExecutionContext Actor =
            new TestDomainExecutionContext(new UserContextMock(), TimeProvider.System);

        public RealDbThingsDb Db => db;

        public async Task SaveAsync()
        {
            db.Things.Add(new TrackedThing(Actor, $"save-{Guid.NewGuid():N}"));
            await db.SaveChangesAsync();
        }

        public async Task CommitAsync()
        {
            await db.BeginTransactionAsync();
            db.Things.Add(new TrackedThing(Actor, $"commit-{Guid.NewGuid():N}"));
            await db.CommitTransactionAsync();
        }

        public async Task RollBackAsync()
        {
            await db.BeginTransactionAsync();
            db.Things.Add(new TrackedThing(Actor, $"rollback-{Guid.NewGuid():N}"));
            await db.SaveChangesAsync();
            await db.RollbackTransactionAsync();
        }
    }

    protected abstract Task<ServiceDbTestExecutionContext<Writes, RealDbThingsDb>> CreateContextAsync(Phases phases);

    [Test(Description = "A single-statement save with no transaction around it runs the post-commit phase")]
    public async Task Should_RunPostCommit_When_ASaveCommitsOnItsOwn()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(w => w.SaveAsync());

        phases.Seen.ShouldBe(["pre-save", "post-commit"]);
    }

    [Test(Description = "A commit runs the post-commit phase once")]
    public async Task Should_RunPostCommitOnce_When_ATransactionCommits()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(w => w.CommitAsync());

        phases.Seen.ShouldBe(["pre-save", "post-commit"]);
    }

    [Test(Description = "A rollback runs the rollback phase, and no post-commit")]
    public async Task Should_RunRollback_When_ATransactionRollsBack()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(w => w.RollBackAsync());

        phases.Seen.ShouldBe(["pre-save", "rollback"]);
    }

    [Test(Description = "A duplicate unique key on a standalone save translates to UniqueViolationException and runs rollback with the failure")]
    public async Task Should_TranslateUniqueViolationAndInvokeRollbackWithException_When_StandaloneSaveDuplicatesKey()
    {
        const string code = "dup-standalone";
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(async w =>
        {
            w.Db.Things.Add(new TrackedThing(Writes.Actor, code));
            await w.Db.SaveChangesAsync();
        });
        phases.Clear();

        var ex = await Should.ThrowAsync<UniqueViolationException>(() => ctx.ActAsync(async w =>
        {
            w.Db.Things.Add(new TrackedThing(Writes.Actor, code));
            await w.Db.SaveChangesAsync();
        }));

        ex.InnerException.ShouldBeOfType<DbUpdateException>();
        phases.Seen.ShouldBe(["pre-save", "rollback"]);
        phases.Exceptions.ShouldHaveSingleItem().ShouldNotBeNull();
        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(1);
    }

    [Test(Description = "A duplicate unique key inside a transaction translates to UniqueViolationException, rolls back, and passes the failure to rollback handlers")]
    public async Task Should_TranslateUniqueViolationAndInvokeRollbackWithException_When_TransactionCommitsDuplicateKey()
    {
        const string code = "dup-tx";
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(async w =>
        {
            w.Db.Things.Add(new TrackedThing(Writes.Actor, code));
            await w.Db.SaveChangesAsync();
        });
        phases.Clear();

        var ex = await Should.ThrowAsync<UniqueViolationException>(() => ctx.ActAsync(async w =>
        {
            await w.Db.BeginTransactionAsync();
            w.Db.Things.Add(new TrackedThing(Writes.Actor, code));
            try
            {
                await w.Db.CommitTransactionAsync();
            }
            finally
            {
                w.Db.HasActiveTransaction.ShouldBeFalse();
            }
        }));

        ex.InnerException.ShouldBeOfType<DbUpdateException>();
        phases.Seen.ShouldBe(["pre-save", "rollback"]);
        phases.Exceptions.ShouldHaveSingleItem().ShouldNotBeNull();
        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(1);
    }

    [Test(Description = "Two independent DbContexts updating the same row trigger ConcurrencyException and run rollback with DbUpdateConcurrencyException")]
    public async Task Should_TranslateConcurrencyConflictAndInvokeRollbackWithException_When_TwoContextsUpdateSameRow()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        var id = await ctx.ActAsync(async w =>
        {
            var thing = new TrackedThing(Writes.Actor, "concurrent-row");
            w.Db.Things.Add(thing);
            await w.Db.SaveChangesAsync();
            return thing.Id;
        });

        var ex = await Should.ThrowAsync<ConcurrencyException>(() => ctx.ActAsync(async mine =>
        {
            var row = await mine.Db.Things.SingleAsync(t => t.Id == id);
            await ctx.ActAsync(async other =>
            {
                var theirs = await other.Db.Things.SingleAsync(t => t.Id == id);
                theirs.Touch(Writes.Actor);
                await other.Db.SaveChangesAsync();
            });

            // Assert only on the losing update.
            phases.Clear();
            row.Touch(Writes.Actor);
            await mine.Db.SaveChangesAsync();
        }));

        ex.InnerException.ShouldBeOfType<DbUpdateConcurrencyException>();
        phases.Seen.ShouldBe(["pre-save", "rollback"]);
        phases.Exceptions.ShouldHaveSingleItem().ShouldBeOfType<DbUpdateConcurrencyException>();
    }

    [Test(Description = "DiscardChanges inside a transaction clears harvested events so rollback fires neither PostCommit nor Rollback")]
    public async Task Should_SuppressPostCommitAndRollback_When_DiscardChangesClearsHarvestedEventsInTransaction()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(async w =>
        {
            await w.Db.BeginTransactionAsync();
            w.Db.Things.Add(new TrackedThing(Writes.Actor, "discarded-row"));
            await w.Db.SaveChangesAsync();
            phases.Seen.ShouldBe(["pre-save"]);

            w.Db.DiscardChanges();
            await w.Db.RollbackTransactionAsync();
        });

        phases.Seen.ShouldBe(["pre-save"]);
        phases.Exceptions.ShouldBeEmpty();
        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(0);
    }

    [Test(Description = "Disposing a context with an uncommitted transaction rolls it back and leaves zero rows")]
    public async Task Should_RollbackAndLeaveZeroRows_When_ContextDisposedWithUncommittedTransaction()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(async w =>
        {
            await w.Db.BeginTransactionAsync();
            w.Db.Things.Add(new TrackedThing(Writes.Actor, "uncommitted-row"));
            await w.Db.SaveChangesAsync();
            w.Db.HasActiveTransaction.ShouldBeTrue();
        });

        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(0);
    }

    [Test(Description = "Three-arg MigrationRunner.RunMigrations resolves IMigrationLock from DI, runs the hook, and releases the lock cleanly")]
    public async Task Should_ResolveMigrationLockFromDiAndReleaseWithoutLeak_When_RunMigrationsCalledTwice()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(w =>
        {
            var hookCalls = 0;

            MigrationRunner.RunMigrations(w.Db, NullLogger.Instance, _ => hookCalls++);
            MigrationRunner.RunMigrations(w.Db, NullLogger.Instance, _ => hookCalls++);

            hookCalls.ShouldBe(2);
            return Task.CompletedTask;
        });
    }
}
