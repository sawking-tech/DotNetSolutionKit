using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NamespaceRoot.ProductName.Common.Domain;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;
using NamespaceRoot.ProductName.Framework.Testing;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;

namespace NamespaceRoot.ProductName.Framework.DomainEvents.Tests.Tests;

/// <summary>
/// Unit tests for <see cref="DomainEventStorage"/> and its clearing through <see cref="DomainEventDbContextLifecycleHook"/>.
/// </summary>
[TestFixture]
[TestOf(typeof(DomainEventStorage))]
[Parallelizable(ParallelScope.All)]
public class DomainEventStorageTests
{
    [Test]
    public void AddEvents_AppendsEventsAndGetEventsReturnsReadOnlyView()
    {
        var storage = new DomainEventStorage();
        var first = new SampleEvent();
        var second = new SampleEvent();

        storage.AddEvents([first]);
        storage.AddEvents([second]);

        var events = storage.GetEvents();
        events.ShouldBe([first, second]);
        events.ShouldBeAssignableTo<IReadOnlyCollection<IDomainEvent>>();
        ((ICollection<IDomainEvent>)events).IsReadOnly.ShouldBeTrue();
    }

    [Test]
    public void Clear_RemovesEventsAndResetsStateFlags()
    {
        var storage = new DomainEventStorage
        {
            LastException = new InvalidOperationException("boom"),
            IsDispatching = true
        };
        storage.AddEvents([new SampleEvent()]);

        storage.Clear();

        storage.GetEvents().ShouldBeEmpty();
        storage.LastException.ShouldBeNull();
        storage.IsDispatching.ShouldBeFalse();
    }

    [TestCase(false, false, TestName = "DiscardChanges clears pending event storage when not dispatching")]
    [TestCase(true, true, TestName = "DiscardChanges preserves pending event storage while dispatching")]
    public async Task DiscardChanges_RespectsIsDispatchingFlag_ViaLifecycleHook(bool isDispatching, bool expectsRetained)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDomainEventCore();
        services.AddDomainEventPersistence();
        services.AddDbContext<StorageTestDbContext>((sp, options) =>
        {
            options.UseInMemoryDatabase($"event-storage-{Guid.NewGuid():N}");
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
            options.ApplyDomainEventInterceptors(sp);
        });
        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();

        using (DomainEventScopeContext.Use(scope.ServiceProvider))
        {
            var db = scope.ServiceProvider.GetRequiredService<StorageTestDbContext>();
            var storage = scope.ServiceProvider.GetRequiredService<IDomainEventStorage>();

            await db.BeginTransactionAsync();
            var entity = new SampleAggregate();
            db.Items.Add(entity);
            await db.SaveChangesAsync();

            storage.GetEvents().ShouldNotBeEmpty();
            storage.IsDispatching = isDispatching;

            db.DiscardChanges();

            if (expectsRetained)
                storage.GetEvents().ShouldNotBeEmpty();
            else
                storage.GetEvents().ShouldBeEmpty();
        }
    }

    private sealed record SampleEvent : IDomainEvent
    {
        public IDomainExecutionContext Context { get; } =
            new TestDomainExecutionContext(UserContextMockFactory.CreateSystemUser(), new TimeProviderMock(DateTimeOffset.UtcNow));
        public DateTimeOffset OccurredAt { get; } = DateTimeOffset.UtcNow;
    }

    private sealed class SampleAggregate : AggregateRoot<Guid>
    {
        public SampleAggregate()
        {
            Id = Guid.NewGuid();
            AddDomainEvent(new SampleEvent());
        }
    }

    private sealed class StorageTestDbContext(DbContextOptions<StorageTestDbContext> options) : DbContextBase(options)
    {
        public DbSet<SampleAggregate> Items => Set<SampleAggregate>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<SampleAggregate>().Ignore(e => e.DomainEvents);
    }
}
