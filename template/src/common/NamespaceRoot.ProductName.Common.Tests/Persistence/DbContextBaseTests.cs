using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Exceptions;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;
using NamespaceRoot.ProductName.Framework.DomainEvents;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;
using NamespaceRoot.ProductName.Framework.Testing;

namespace NamespaceRoot.ProductName.Common.Tests.Persistence;

/// <summary>
/// The transaction and change-tracking behaviour every service context inherits.
/// </summary>
/// <remarks>
/// Both cases here are about what happens on the failure path, which is where a context is least
/// often exercised and most often wrong: services all follow the same shape of committing inside a
/// try and rolling back from the catch, so a context that mishandles either loses the caller's
/// original error in every one of them at once.
/// </remarks>
[TestFixture]
public class DbContextBaseTests
{
    private CatalogueDbContext _context = null!;

    [SetUp]
    public void SetUp() =>
        _context = new CatalogueDbContext(new DbContextOptionsBuilder()
            .UseInMemoryDatabase($"catalogue-txn-{TestContext.CurrentContext.Test.ID}")
            .Options);

    [TearDown]
    public void TearDown() => _context.Dispose();

    [Test]
    public void Rolling_back_with_nothing_to_roll_back_is_not_an_error()
    {
        // The shape every service writes: commit in the try, roll back from the catch. A commit that
        // failed has already released its transaction, so by the time the catch runs there is nothing
        // left to undo. Complaining about that here would replace the failure being handled with a
        // complaint about the handling, and the caller would never learn why the write actually failed.
        Should.NotThrow(async () => await _context.RollbackTransactionAsync());
    }

    [Test]
    public async Task Discarding_changes_drops_the_events_raised_while_making_them()
    {
        var region = new Region(Guid.NewGuid(), "Europe");
        var plan = new Plan(Guid.NewGuid(), "Basic", 500, isActive: true, region);
        _context.Add(plan);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var tracked = await _context.Plans.SingleAsync(p => p.Id == plan.Id);
        tracked.Reprice(900, new TestDomainExecutionContext(
            UserContextMockFactory.CreateSystemUser(), TimeProvider.System));

        _context.DiscardChanges();

        // Left in place, the event would still be waiting on the entity, and the next save through this
        // context would publish a repricing that was never written.
        ((IHasDomainEvents)tracked).DomainEvents.ShouldBeEmpty();
        _context.Entry(tracked).State.ShouldBe(EntityState.Unchanged);
    }

    [Test]
    public async Task Discarding_changes_forgets_rows_that_were_never_written()
    {
        var region = new Region(Guid.NewGuid(), "Asia");
        var plan = new Plan(Guid.NewGuid(), "Regional", 900, isActive: true, region);
        _context.Add(plan);

        _context.DiscardChanges();

        _context.Entry(plan).State.ShouldBe(EntityState.Detached);
        (await _context.Plans.CountAsync()).ShouldBe(0);
    }

    [TestCase("commit", TestName = "Lifecycle hook is notified after commit")]
    [TestCase("rollback", TestName = "Lifecycle hook is notified after rollback")]
    [TestCase("discard", TestName = "Lifecycle hook is notified after discard")]
    public async Task Lifecycle_hook_receives_neutral_notifications(string operation)
    {
        var hook = new RecordingLifecycleHook();
        var services = new ServiceCollection();
        services.AddSingleton<IDbContextLifecycleHook>(hook);
        services.AddDbContext<CatalogueDbContext>(options =>
        {
            options.UseInMemoryDatabase($"catalogue-hook-{Guid.NewGuid():N}");
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        });
        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogueDbContext>();

        switch (operation)
        {
            case "commit":
                await db.BeginTransactionAsync();
                await db.CommitTransactionAsync();
                hook.Events.ShouldBe(["committed:non-relational"]);
                break;
            case "rollback":
                await db.BeginTransactionAsync();
                await db.RollbackTransactionAsync();
                hook.Events.ShouldBe(["rolled-back:non-relational"]);
                break;
            case "discard":
                db.DiscardChanges();
                hook.Events.ShouldBe(["discarded"]);
                break;
        }
    }

    [TestCase("dbcontext-dispose", TestName = "Disposing through DbContext disposes the active transaction")]
    [TestCase("async-disposable", TestName = "Disposing through IAsyncDisposable disposes the active transaction")]
    [TestCase("di-scope-dispose", TestName = "Disposing the DI scope disposes the active transaction")]
    public async Task Disposing_context_clears_active_transaction(string mode)
    {
        var services = new ServiceCollection();
        services.AddDbContext<CatalogueDbContext>(options =>
        {
            options.UseInMemoryDatabase($"catalogue-dispose-{Guid.NewGuid():N}");
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        });
        await using var sp = services.BuildServiceProvider();
        var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogueDbContext>();

        await db.BeginTransactionAsync();
        db.HasActiveTransaction.ShouldBeTrue();

        switch (mode)
        {
            case "dbcontext-dispose":
                ((DbContext)db).Dispose();
                db.HasActiveTransaction.ShouldBeFalse();
                await scope.DisposeAsync();
                break;
            case "async-disposable":
                await ((IAsyncDisposable)db).DisposeAsync();
                db.HasActiveTransaction.ShouldBeFalse();
                await scope.DisposeAsync();
                break;
            case "di-scope-dispose":
                await scope.DisposeAsync();
                db.HasActiveTransaction.ShouldBeFalse();
                break;
        }
    }

    [Test(Description = "CommitTransactionAsync rolls back with CancellationToken.None when commit is cancelled mid-flight")]
    public async Task Commit_rolls_back_cleanly_when_cancelled_mid_commit()
    {
        var hook = new RecordingLifecycleHook();
        var tx = new CancellingTransaction();
        var services = new ServiceCollection();
        services.AddSingleton<IDbContextLifecycleHook>(hook);
        await using var sp = services.BuildServiceProvider();

        await using var internalServices = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .Replace(ServiceDescriptor.Scoped<IDbContextTransactionManager>(_ => new StubTransactionManager(tx)))
            .BuildServiceProvider();
        var options = new DbContextOptionsBuilder<CatalogueDbContext>()
            .UseInMemoryDatabase($"catalogue-cancel-int-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(internalServices)
            .UseApplicationServiceProvider(sp)
            .Options;
        await using var db = new CatalogueDbContext(options);

        using var cts = new CancellationTokenSource();
        tx.OnCommit = () => cts.Cancel();

        await db.BeginTransactionAsync(cts.Token);
        await Should.ThrowAsync<OperationCanceledException>(() => db.CommitTransactionAsync(cts.Token));

        tx.RollbackCalled.ShouldBeTrue();
        tx.RollbackTokenWasCancelled.ShouldBeFalse();
        db.HasActiveTransaction.ShouldBeFalse();
        hook.Events.ShouldBe(["rolled-back:non-relational"]);
    }

    [Test(Description = "CommitTransactionAsync preserves the original failure when rollback also throws")]
    public async Task Commit_preserves_original_exception_when_rollback_throws()
    {
        var hook = new RecordingLifecycleHook();
        var tx = new CancellingTransaction
        {
            OnCommit = () => throw new InvalidOperationException("commit failed"),
            OnRollback = () => throw new IOException("connection lost")
        };
        var services = new ServiceCollection();
        services.AddSingleton<IDbContextLifecycleHook>(hook);
        await using var sp = services.BuildServiceProvider();

        await using var internalServices = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .Replace(ServiceDescriptor.Scoped<IDbContextTransactionManager>(_ => new StubTransactionManager(tx)))
            .BuildServiceProvider();
        var options = new DbContextOptionsBuilder<CatalogueDbContext>()
            .UseInMemoryDatabase($"catalogue-rollback-throw-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(internalServices)
            .UseApplicationServiceProvider(sp)
            .Options;
        await using var db = new CatalogueDbContext(options);

        await db.BeginTransactionAsync();
        var thrown = await Should.ThrowAsync<InvalidOperationException>(() => db.CommitTransactionAsync());

        thrown.Message.ShouldBe("commit failed");
        tx.RollbackCalled.ShouldBeTrue();
        db.HasActiveTransaction.ShouldBeFalse();
        hook.SaveFailures.ShouldHaveSingleItem().ShouldBeSameAs(thrown);
    }

    [TestCase("classifier-true", true, TestName = "Unique violation classifier wraps DbUpdateException and notifies lifecycle hooks")]
    [TestCase("classifier-false", false, TestName = "Non-matching error classifier rethrows original DbUpdateException")]
    [TestCase("no-classifier", false, TestName = "Unregistered error classifier rethrows original DbUpdateException")]
    [TestCase("no-sp", false, TestName = "Null ApplicationServiceProvider rethrows original DbUpdateException")]
    public async Task SaveChangesAsync_classifies_db_update_exception_via_registered_classifier(
        string mode, bool expectsUniqueViolation)
    {
        var hook = new RecordingLifecycleHook();
        var dbUpdateEx = new DbUpdateException("save failed", new InvalidOperationException("inner error"));

        if (mode == "no-sp")
        {
            var standaloneOptions = new DbContextOptionsBuilder<CatalogueDbContext>()
                .UseInMemoryDatabase($"catalogue-unique-nosp-{Guid.NewGuid():N}")
                .AddInterceptors(new ThrowingOnceSaveInterceptor(dbUpdateEx))
                .Options;
            await using var standaloneDb = new CatalogueDbContext(standaloneOptions);

            var thrownNoSp = await Should.ThrowAsync<DbUpdateException>(() => standaloneDb.SaveChangesAsync());
            thrownNoSp.ShouldBeSameAs(dbUpdateEx);
            return;
        }

        var services = new ServiceCollection();
        services.AddSingleton<IDbContextLifecycleHook>(hook);
        if (mode == "classifier-true")
            services.AddSingleton<IDbErrorClassifier>(new StubDbErrorClassifier(_ => true));
        else if (mode == "classifier-false")
            services.AddSingleton<IDbErrorClassifier>(new StubDbErrorClassifier(_ => false));

        services.AddDbContext<CatalogueDbContext>(options =>
        {
            options.UseInMemoryDatabase($"catalogue-unique-{Guid.NewGuid():N}");
            options.AddInterceptors(new ThrowingOnceSaveInterceptor(dbUpdateEx));
        });
        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogueDbContext>();

        if (expectsUniqueViolation)
        {
            var thrown = await Should.ThrowAsync<UniqueViolationException>(() => db.SaveChangesAsync());
            thrown.InnerException.ShouldBeSameAs(dbUpdateEx);
            hook.SaveFailures.ShouldHaveSingleItem().ShouldBeSameAs(dbUpdateEx);
        }
        else
        {
            var thrown = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            thrown.ShouldBeSameAs(dbUpdateEx);
            hook.SaveFailures.ShouldBeEmpty();
        }
    }

    [Test(Description = "MigrationRunner fails with an actionable message when IMigrationLock is not registered")]
    public void MigrationRunner_throws_when_migration_lock_is_unregistered()
    {
        var error = Should.Throw<InvalidOperationException>(() =>
            MigrationRunner.RunMigrations(_context, NullLogger.Instance));

        error.Message.ShouldContain(nameof(IMigrationLock));
        error.Message.ShouldContain("AddPostgresPersistence");
        error.Message.ShouldContain("AddSqlServerPersistence");
    }

    [Test(Description = "DiscardChanges resets non-Entity tracked entry states and clears IDomainEventStorage via hook after uncommitted SaveChangesAsync")]
    public async Task Discard_changes_resets_non_entity_entries_and_clears_event_storage()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDomainEventCore();
        services.AddDomainEventPersistence();
        services.AddDbContext<PlainEntriesDbContext>((sp, options) =>
        {
            options.UseInMemoryDatabase($"plain-discard-{Guid.NewGuid():N}");
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
            options.ApplyDomainEventInterceptors(sp);
        });
        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();

        using (DomainEventScopeContext.Use(scope.ServiceProvider))
        {
            var db = scope.ServiceProvider.GetRequiredService<PlainEntriesDbContext>();
            var storage = scope.ServiceProvider.GetRequiredService<IDomainEventStorage>();
            var execution = new TestDomainExecutionContext(UserContextMockFactory.CreateSystemUser(), TimeProvider.System);

            var existing = new PlainRecord { Id = Guid.NewGuid(), Name = "saved" };
            db.Records.Add(existing);
            await db.SaveChangesAsync();

            await db.BeginTransactionAsync();
            var region = new Region(Guid.NewGuid(), "North");
            var plan = new Plan(Guid.NewGuid(), "Starter", 100, isActive: true, region);
            plan.Reprice(200, execution);
            db.Add(plan);
            await db.SaveChangesAsync();
            storage.GetEvents().ShouldNotBeEmpty();

            var added = new PlainRecord { Id = Guid.NewGuid(), Name = "unsaved" };
            db.Records.Add(added);
            existing.Name = "changed";

            db.DiscardChanges();

            // State is reset to Detached/Unchanged (property values on the in-memory object are not reverted).
            db.Entry(added).State.ShouldBe(EntityState.Detached);
            db.Entry(existing).State.ShouldBe(EntityState.Unchanged);
            storage.GetEvents().ShouldBeEmpty();
        }
    }

    private sealed class StubDbErrorClassifier(Func<Exception, bool> predicate) : IDbErrorClassifier
    {
        public bool IsUniqueViolation(Exception exception) => predicate(exception);
    }

    private sealed class RecordingLifecycleHook : IDbContextLifecycleHook
    {
        public List<string> Events { get; } = [];
        public List<Exception> SaveFailures { get; } = [];

        public Task OnTransactionCommittedAsync(DbContext context, bool isRelational, CancellationToken cancellationToken = default)
        {
            Events.Add(isRelational ? "committed:relational" : "committed:non-relational");
            return Task.CompletedTask;
        }

        public Task OnTransactionRolledBackAsync(DbContext context, bool isRelational, CancellationToken cancellationToken = default)
        {
            Events.Add(isRelational ? "rolled-back:relational" : "rolled-back:non-relational");
            return Task.CompletedTask;
        }

        public Task OnSaveFailedAsync(DbContext context, bool isRelational, Exception exception, CancellationToken cancellationToken = default)
        {
            SaveFailures.Add(exception);
            return Task.CompletedTask;
        }

        public void OnChangesDiscarded(DbContext context) => Events.Add("discarded");
    }

    private sealed class ThrowingOnceSaveInterceptor(Exception exception) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw exception;
    }

    private sealed class StubTransactionManager(IDbContextTransaction transaction) : IDbContextTransactionManager
    {
        public IDbContextTransaction? CurrentTransaction { get; private set; }

        public IDbContextTransaction BeginTransaction() => CurrentTransaction = transaction;

        public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentTransaction = transaction);

        public void CommitTransaction() { }
        public Task CommitTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RollbackTransaction() { }
        public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ResetState() => CurrentTransaction = null;
        public Task ResetStateAsync(CancellationToken cancellationToken = default)
        {
            CurrentTransaction = null;
            return Task.CompletedTask;
        }
    }

    private sealed class CancellingTransaction : IDbContextTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public Action? OnCommit { get; set; }
        public Action? OnRollback { get; set; }
        public bool RollbackCalled { get; private set; }
        public bool RollbackTokenWasCancelled { get; private set; }

        public void Commit() { }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            OnCommit?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public void Rollback()
        {
            RollbackCalled = true;
            OnRollback?.Invoke();
        }

        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            RollbackCalled = true;
            RollbackTokenWasCancelled = cancellationToken.IsCancellationRequested;
            OnRollback?.Invoke();
            return Task.CompletedTask;
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class PlainRecord
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class PlainEntriesDbContext(DbContextOptions<PlainEntriesDbContext> options) : DbContextBase(options)
    {
        public DbSet<PlainRecord> Records => Set<PlainRecord>();
        public DbSet<Plan> Plans => Set<Plan>();
        public DbSet<Region> Regions => Set<Region>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<PlainRecord>().HasKey(r => r.Id);
        }
    }
}
