using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NamespaceRoot.ProductName.Framework.DomainEvents.Handlers;
using NamespaceRoot.ProductName.Common.Domain;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Exceptions;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;
using NamespaceRoot.ProductName.Framework.DomainEvents;
using NamespaceRoot.ProductName.Framework.Testing;

namespace NamespaceRoot.ProductName.Framework.DomainEvents.Tests.Tests.Events;

/// <summary>
/// Every way a write becomes final runs the phase after it, once: a save with no transaction around it
/// (which EF Core sends without a transaction at all), a commit, a rollback - on the in-memory provider of
/// the service tests, where no transaction event ever fires.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class DomainEventPhasesOnSaveTests
{
    public sealed record Created(IDomainExecutionContext Context, Guid Id) : IDomainEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = Context.TimeProvider.GetUtcNow();
    }

    public sealed class Thing : AggregateRoot<Guid>
    {
        private Thing() { }

        public Thing(IDomainExecutionContext context)
        {
            Id = Guid.NewGuid();
            Version = Guid.NewGuid();
            AddDomainEvent(new Created(context, Id));
        }

        [ConcurrencyCheck]
        public Guid Version { get; private set; }

        public void Touch(IDomainExecutionContext context)
        {
            Version = Guid.NewGuid();
            AddDomainEvent(new Created(context, Id));
        }
    }

    public sealed class ThingsDb(DbContextOptions<ThingsDb> options) : DbContextBase(options)
    {
        public DbSet<Thing> Things => Set<Thing>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Thing>().Ignore(t => t.DomainEvents);
    }

    public sealed class Phases
    {
        public List<string> Seen { get; } = [];
        public List<Exception?> Exceptions { get; } = [];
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

    public sealed class Writes(ThingsDb db)
    {
        private static readonly IDomainExecutionContext Actor =
            new TestDomainExecutionContext(new UserContextMock(), TimeProvider.System);

        public async Task SaveAsync()
        {
            db.Things.Add(new Thing(Actor));
            await db.SaveChangesAsync();
        }

        public async Task CommitAsync()
        {
            await db.BeginTransactionAsync();
            db.Things.Add(new Thing(Actor));
            await db.CommitTransactionAsync();
        }

        public async Task RollBackAsync()
        {
            await db.BeginTransactionAsync();
            db.Things.Add(new Thing(Actor));
            await db.SaveChangesAsync();
            await db.RollbackTransactionAsync();
        }
    }

    private static InMemoryTestExecutionContext<Writes, ThingsDb> Context(Phases phases)
    {
        var context = new InMemoryTestExecutionContext<Writes, ThingsDb>();
        context.Register(phases);
        context.Services.AddLogging();
        context.Services.AddDomainEvents(typeof(BeforeSave), typeof(AfterCommit), typeof(OnRollback));
        return context;
    }

    [Test(Description = "A save with no transaction around it runs the post-commit phase once it returns")]
    public async Task Should_RunPostCommit_When_ASaveCommitsOnItsOwn()
    {
        var phases = new Phases();
        await using var ctx = Context(phases);

        await ctx.ActAsync(w => w.SaveAsync());

        phases.Seen.ShouldBe(["pre-save", "post-commit"]);
    }

    [Test(Description = "A commit runs the post-commit phase once, after the save inside it")]
    public async Task Should_RunPostCommitOnce_When_ATransactionCommits()
    {
        var phases = new Phases();
        await using var ctx = Context(phases);

        await ctx.ActAsync(w => w.CommitAsync());

        phases.Seen.ShouldBe(["pre-save", "post-commit"]);
    }

    [Test(Description = "A rollback runs the rollback phase, and no post-commit")]
    public async Task Should_RunRollback_When_ATransactionRollsBack()
    {
        var phases = new Phases();
        await using var ctx = Context(phases);

        await ctx.ActAsync(w => w.RollBackAsync());

        phases.Seen.ShouldBe(["pre-save", "rollback"]);
    }

    [TestCase(false, TestName = "Standalone save failure passes non-null Exception to IDomainRollbackHandler")]
    [TestCase(true, TestName = "Concurrency failure on standalone save passes DbUpdateConcurrencyException to IDomainRollbackHandler")]
    public async Task Should_PassExceptionToRollbackHandler_When_StandaloneSaveFails(bool concurrencyConflict)
    {
        var phases = new Phases();
        var actor = new TestDomainExecutionContext(new UserContextMock(), TimeProvider.System);

        if (concurrencyConflict)
        {
            await using var raceCtx = Context(phases);
            var existingId = await raceCtx.ExecuteAsync<ThingsDb, Guid>(async db =>
            {
                var thing = new Thing(actor);
                db.Things.Add(thing);
                await db.SaveChangesAsync();
                return thing.Id;
            });

            IServiceProvider? raceSp = null;
            var ex = await Should.ThrowAsync<ConcurrencyException>(() => raceCtx.ExecuteAsync<ThingsDb>(
                async db =>
                {
                    var mine = await db.Things.SingleAsync(t => t.Id == existingId);
                    await raceCtx.ExecuteAsync<ThingsDb>(async other =>
                    {
                        var theirs = await other.Things.SingleAsync(t => t.Id == existingId);
                        theirs.Touch(actor);
                        await other.SaveChangesAsync();
                    });

                    // Clear after the competing save so we assert only on the failing save.
                    phases.Seen.Clear();
                    phases.Exceptions.Clear();

                    using (DomainEventScopeContext.Use(raceSp!))
                    {
                        mine.Touch(actor);
                        await db.SaveChangesAsync();
                    }
                },
                configure: sp => raceSp = sp));

            ex.InnerException.ShouldBeOfType<DbUpdateConcurrencyException>();
            phases.Seen.ShouldBe(["pre-save", "rollback"]);
            phases.Exceptions.ShouldHaveSingleItem().ShouldBeOfType<DbUpdateConcurrencyException>();
            return;
        }

        // Non-concurrency standalone save failure: verify SaveChangesFailedAsync captures the
        // exception and dispatches rollback when no transaction is open.
        await using var ctx = Context(phases);
        IServiceProvider? scopeSp = null;
        await ctx.ExecuteAsync<ThingsDb>(
            async db =>
            {
                using (DomainEventScopeContext.Use(scopeSp!))
                {
                    var interceptor = scopeSp!.GetRequiredService<DomainEventPreSaveInterceptor>();
                    var storage = scopeSp!.GetRequiredService<IDomainEventStorage>();
                    var thing = new Thing(actor);
                    storage.AddEvents([new Created(actor, thing.Id)]);

                    var failure = new InvalidOperationException("Simulated save failure");
                    var errorEventData = new DbContextErrorEventData(
                        eventDefinition: null!,
                        messageGenerator: null!,
                        context: db,
                        exception: failure);
                    await interceptor.SaveChangesFailedAsync(errorEventData, CancellationToken.None);
                }
            },
            configure: sp => scopeSp = sp);

        phases.Seen.ShouldBe(["rollback"]);
        phases.Exceptions.ShouldHaveSingleItem().ShouldBeOfType<InvalidOperationException>()
            .Message.ShouldBe("Simulated save failure");
    }

    [Test(Description = "Concurrency conflict inside an explicit transaction captures DbUpdateConcurrencyException for RollbackTransactionAsync")]
    public async Task Should_PassDbUpdateConcurrencyExceptionToRollbackHandler_When_TransactionRollsBackAfterConflict()
    {
        var phases = new Phases();
        var actor = new TestDomainExecutionContext(new UserContextMock(), TimeProvider.System);
        await using var raceCtx = Context(phases);

        var existingId = await raceCtx.ExecuteAsync<ThingsDb, Guid>(async db =>
        {
            var thing = new Thing(actor);
            db.Things.Add(thing);
            await db.SaveChangesAsync();
            return thing.Id;
        });

        IServiceProvider? raceSp = null;
        await raceCtx.ExecuteAsync<ThingsDb>(
            async db =>
            {
                var mine = await db.Things.SingleAsync(t => t.Id == existingId);
                await raceCtx.ExecuteAsync<ThingsDb>(async other =>
                {
                    var theirs = await other.Things.SingleAsync(t => t.Id == existingId);
                    theirs.Touch(actor);
                    await other.SaveChangesAsync();
                });

                phases.Seen.Clear();
                phases.Exceptions.Clear();

                using (DomainEventScopeContext.Use(raceSp!))
                {
                    await db.BeginTransactionAsync();
                    mine.Touch(actor);
                    var ex = await Should.ThrowAsync<ConcurrencyException>(() => db.SaveChangesAsync());
                    ex.InnerException.ShouldBeOfType<DbUpdateConcurrencyException>();
                    phases.Seen.ShouldBe(["pre-save"]);
                    await db.RollbackTransactionAsync();
                }
            },
            configure: sp => raceSp = sp);

        phases.Seen.ShouldBe(["pre-save", "rollback"]);
        phases.Exceptions.ShouldHaveSingleItem().ShouldBeOfType<DbUpdateConcurrencyException>();
    }

    [Test(Description = "An eventless failing save does not leak LastException into a later rollback, and repeated HandleSaveFailureAsync preserves the first failure")]
    public async Task Should_NotLeakLastException_When_EventlessSaveFailsOrFailureReportedTwice()
    {
        var phases = new Phases();
        var actor = new TestDomainExecutionContext(new UserContextMock(), TimeProvider.System);
        await using var ctx = Context(phases);

        IServiceProvider? scopeSp = null;
        await ctx.ExecuteAsync<ThingsDb>(
            async db =>
            {
                using (DomainEventScopeContext.Use(scopeSp!))
                {
                    var storage = scopeSp!.GetRequiredService<IDomainEventStorage>();
                    var staleError = new InvalidOperationException("stale eventless error");

                    // 1. Failing save with NO pending domain events must not poison storage.LastException.
                    await DomainEventCompletion.HandleSaveFailureAsync(db, staleError, CancellationToken.None);
                    storage.LastException.ShouldBeNull();

                    // 2. Subsequent transactional failure with an event records the first exception and
                    // ignores a second HandleSaveFailureAsync call.
                    var firstError = new InvalidOperationException("first error");
                    var secondError = new InvalidOperationException("second error");
                    await db.BeginTransactionAsync();
                    storage.AddEvents([new Created(actor, Guid.NewGuid())]);

                    await DomainEventCompletion.HandleSaveFailureAsync(db, firstError, CancellationToken.None);
                    await DomainEventCompletion.HandleSaveFailureAsync(db, secondError, CancellationToken.None);
                    storage.LastException.ShouldBeSameAs(firstError);

                    await db.RollbackTransactionAsync();
                }
            },
            configure: sp => scopeSp = sp);

        phases.Seen.ShouldBe(["rollback"]);
        phases.Exceptions.ShouldHaveSingleItem().ShouldBeOfType<InvalidOperationException>()
            .Message.ShouldBe("first error");
    }
}
