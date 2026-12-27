using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using NamespaceRoot.ProductName.Common.Domain;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Exceptions;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Framework.DomainEvents.Handlers;
using NamespaceRoot.ProductName.Framework.Testing;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;

namespace NamespaceRoot.ProductName.Framework.DomainEvents.Tests.Integration;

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

        public static TrackedThing CreateCompanion(string code) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Version = Guid.NewGuid(),
        };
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
        public Func<RealDbThingsDb, Created, CancellationToken, Task>? OnPreSave { get; set; }
        public Action<Created>? OnPostCommit { get; set; }
        public CapturingLoggerProvider LoggerProvider { get; } = new();

        public void Clear()
        {
            Seen.Clear();
            Exceptions.Clear();
            lock (LoggerProvider.Entries)
                LoggerProvider.Entries.Clear();
        }
    }

    public sealed class BeforeSave(Phases phases, RealDbThingsDb db) : IDomainPreSaveHandler<Created>
    {
        public async Task Handle(Created e, CancellationToken ct, object? data = null)
        {
            phases.Seen.Add("pre-save");
            if (phases.OnPreSave is not null)
                await phases.OnPreSave(db, e, ct);
        }
    }

    public sealed class AfterCommit(Phases phases) : IDomainPostCommitHandler<Created>
    {
        public Task Handle(Created e, CancellationToken ct, object? data = null)
        {
            phases.Seen.Add("post-commit");
            phases.OnPostCommit?.Invoke(e);
            return Task.CompletedTask;
        }
    }

    internal sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);

        public void Dispose() { }
    }

    private sealed class CapturingLogger(List<(LogLevel Level, Exception? Exception, string Message)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (entries)
                entries.Add((logLevel, exception, formatter(state, exception)));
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
        phases.Exceptions.ShouldHaveSingleItem().ShouldBeOfType<DbUpdateException>();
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
        phases.Exceptions.ShouldHaveSingleItem().ShouldBeAssignableTo<System.Data.Common.DbException>();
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

        phases.Seen.ShouldBe(["pre-save"]);
        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(0);
    }

    [Test(Description = "PreSave mutations commit atomically with the triggering entity and roll back together on failure")]
    public async Task Should_PersistPreSaveMutationsAtomically_AndRollBackWithTransaction()
    {
        var phases = new Phases
        {
            OnPreSave = (db, e, _) =>
            {
                db.Things.Add(TrackedThing.CreateCompanion($"companion-{e.Id:N}"));
                return Task.CompletedTask;
            },
        };
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(async w =>
        {
            await w.Db.BeginTransactionAsync();
            w.Db.Things.Add(new TrackedThing(Writes.Actor, "primary-commit"));
            await w.Db.CommitTransactionAsync();
        });

        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(2);

        phases.Clear();
        await Should.ThrowAsync<UniqueViolationException>(() => ctx.ActAsync(async w =>
        {
            await w.Db.BeginTransactionAsync();
            w.Db.Things.Add(new TrackedThing(Writes.Actor, "primary-commit"));
            await w.Db.CommitTransactionAsync();
        }));

        phases.Seen.ShouldBe(["pre-save", "rollback"]);
        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(2);
    }

    [Test(Description = "Throwing in IDomainPreSaveHandler rolls back the database write and does not run PostCommit")]
    public async Task Should_RollBackDatabaseWrite_When_PreSaveHandlerThrows()
    {
        var phases = new Phases
        {
            OnPreSave = (_, _, _) => throw new InvalidOperationException("pre-save boom"),
        };
        await using var ctx = await CreateContextAsync(phases);

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => ctx.ActAsync(async w =>
        {
            await w.Db.BeginTransactionAsync();
            w.Db.Things.Add(new TrackedThing(Writes.Actor, "presave-throw"));
            await w.Db.CommitTransactionAsync();
        }));

        ex.Message.ShouldBe("pre-save boom");
        phases.Seen.ShouldNotContain("post-commit");
        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(0);
    }

    [Test(Description = "Throwing in IDomainPostCommitHandler is logged at Error level and swallowed while the committed row remains persisted")]
    public async Task Should_KeepCommittedRow_When_PostCommitHandlerThrows()
    {
        var phases = new Phases
        {
            OnPostCommit = _ => throw new InvalidOperationException("post-commit boom"),
        };
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(async w =>
        {
            await w.Db.BeginTransactionAsync();
            w.Db.Things.Add(new TrackedThing(Writes.Actor, "postcommit-throw"));
            await w.Db.CommitTransactionAsync();
        });

        phases.Seen.ShouldBe(["pre-save", "post-commit"]);
        phases.LoggerProvider.Entries
            .ShouldContain(e => e.Level == LogLevel.Error && e.Exception != null && e.Exception.Message == "post-commit boom");
        (await ctx.ActAsync(w => w.Db.Things.CountAsync())).ShouldBe(1);
    }

    [Test(Description = "Three-arg MigrationRunner.RunMigrations resolves IMigrationLock from DI, runs the hook, and releases the lock cleanly")]
    public async Task Should_ResolveMigrationLockFromDiAndReleaseWithoutLeak_When_RunMigrationsCalledTwice()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(w =>
        {
            var hookCalls = 0;
            var logger = phases.LoggerProvider.CreateLogger("migrations");

            MigrationRunner.RunMigrations(w.Db, logger, _ => hookCalls++);
            MigrationRunner.RunMigrations(w.Db, logger, _ => hookCalls++);

            hookCalls.ShouldBe(2);
            phases.LoggerProvider.Entries.Where(e => e.Level == LogLevel.Error).ShouldBeEmpty();
            return Task.CompletedTask;
        });
    }

    [Test(Description = "MigrationRunner.RunMigrations uses a separate migration connection string, scrubs credentials in logs, and restores the original connection string")]
    public async Task Should_UseSeparateMigrationConnectionAndRestoreOriginal_When_OverrideProvided()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(w =>
        {
            var original = w.Db.Database.GetConnectionString()!;
            var separate = original.Contains(';')
                ? $"{original};Application Name=dsk_mig_override"
                : original;
            string? observedInsideHook = null;
            var logger = phases.LoggerProvider.CreateLogger("migrations");

            MigrationRunner.RunMigrations(
                w.Db,
                logger,
                db => observedInsideHook = db.Database.GetConnectionString(),
                migrationConnectionString: separate);

            observedInsideHook.ShouldBe(separate);
            w.Db.Database.GetConnectionString().ShouldBe(original);
            phases.LoggerProvider.Entries
                .ShouldContain(e => e.Message.Contains("separate migration connection target", StringComparison.OrdinalIgnoreCase));
            phases.LoggerProvider.Entries
                .ShouldNotContain(e => e.Message.Contains("Password=", StringComparison.OrdinalIgnoreCase)
                    || e.Message.Contains("Pwd=", StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        });
    }

    [Test(Description = "MigrationRunner.VerifyNoPendingMigrations succeeds when no migrations are pending and throws listing pending migrations otherwise")]
    public async Task Should_VerifyNoPendingMigrations_When_CheckingDatabaseState()
    {
        var phases = new Phases();
        await using var ctx = await CreateContextAsync(phases);

        await ctx.ActAsync(w =>
        {
            var logger = phases.LoggerProvider.CreateLogger("migrations");
            Should.NotThrow(() => MigrationRunner.VerifyNoPendingMigrations(w.Db, logger));
            return Task.CompletedTask;
        });

        await ctx.ActAsync(w =>
        {
            var logger = phases.LoggerProvider.CreateLogger("migrations");
            var options = new DbContextOptionsBuilder<RealDbThingsDb>()
                .UseSolutionDatabase(w.Db.Database.GetConnectionString()!)
                .ReplaceService<IMigrationsAssembly, SinglePendingMigrationAssembly>()
                .Options;
            using var pendingDb = new RealDbThingsDb(options);

            var ex = Should.Throw<InvalidOperationException>(() =>
                MigrationRunner.VerifyNoPendingMigrations(pendingDb, logger));
            ex.Message.ShouldContain("20260101000000_FakePending");
            ex.Message.ShouldContain("--migrate-only");
            return Task.CompletedTask;
        });
    }

    private sealed class SinglePendingMigrationAssembly : IMigrationsAssembly
    {
        private readonly Dictionary<string, TypeInfo> _migrations = new()
        {
            ["20260101000000_FakePending"] = typeof(FakePendingMigration).GetTypeInfo(),
        };

        public IReadOnlyDictionary<string, TypeInfo> Migrations => _migrations;
        public ModelSnapshot? ModelSnapshot => null;
        public Assembly Assembly => typeof(SinglePendingMigrationAssembly).Assembly;

        public string? FindMigrationId(string nameOrId) =>
            _migrations.Keys.FirstOrDefault(k => string.Equals(k, nameOrId, StringComparison.OrdinalIgnoreCase));

        public Migration CreateMigration(TypeInfo migrationClass, string activeProvider) => new FakePendingMigration();
    }

    private sealed class FakePendingMigration : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) { }
    }
}
