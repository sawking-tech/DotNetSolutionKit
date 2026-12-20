using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NamespaceRoot.ProductName.Common.Application.Messaging;
using NamespaceRoot.ProductName.Common.Attributes;
using NamespaceRoot.ProductName.Common.Contracts.Messaging.Audit;
using NamespaceRoot.ProductName.Common.Domain;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Domain.Messaging;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;
using NamespaceRoot.ProductName.Framework.DomainEvents;
using NamespaceRoot.ProductName.Framework.DomainEvents.Handlers;
using NamespaceRoot.ProductName.Framework.Testing;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;

namespace NamespaceRoot.ProductName.Framework.Audit.Tests.Integration;

/// <summary>
/// Proves on a real database that committing an auditable entity with a PostCommit handler routes
/// the handler's <see cref="AuditRecordedV1"/> message to the fresh PostCommit scope's
/// <see cref="IMessageBus"/> rather than the active outer HTTP scope, while nested domain events
/// raised inside PostCommit stay suppressed.
/// </summary>
internal abstract class AuditPostCommitOnRealDbTests
{
    private string? _database;
    private string _connection = null!;

    [SetUp]
    public async Task CreateDatabase()
    {
        var name = $"audit_postcommit_{Guid.NewGuid():N}";
        _connection = await CreateDatabaseAsync(name);
        _database = name;
        var options = new DbContextOptionsBuilder<AuditRealDbContext>()
            .UseSolutionDatabase(_connection)
            .Options;
        await using var db = new AuditRealDbContext(options);
        await db.Database.EnsureCreatedAsync();
    }

    [TearDown]
    public async Task DropDatabase()
    {
        if (_database is not null)
            await DropDatabaseAsync(_database);
    }

    protected abstract Task<string> CreateDatabaseAsync(string name);

    protected abstract Task DropDatabaseAsync(string name);

    protected abstract void ConfigureDatabase(DbContextOptionsBuilder options, string connection);

    [Test(Description = "Inside a real-DB PostCommit transaction, AuditSaveChangesInterceptor uses the fresh scope's IMessageBus and suppresses nested domain events")]
    public async Task Should_ResolveFreshScopeBusAndSuppressNestedEvents_When_AuditingInsidePostCommitTransaction()
    {
        var timeProvider = new TimeProviderMock(DateTimeOffset.UtcNow);
        var actor = UserContextMockFactory.CreateJwtUser(timeProvider);
        var busTracker = new BusTracker();
        var nestedTracker = new NestedEventTracker();
        var httpContextAccessor = new MutableHttpContextAccessor();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHttpContextAccessor>(httpContextAccessor);
        services.AddSingleton(busTracker);
        services.AddSingleton(nestedTracker);
        services.AddAuditPersistence();
        services.AddDomainEventCore();
        services.AddDomainEventPersistence();
        services.AddSolutionDatabasePersistence<AuditRealDbContext>();
        services.AddScoped<IDomainPostCommitHandler<TriggerDomainEvent>, AuditingPostCommitHandler>();
        services.AddScoped<IDomainPostCommitHandler<NestedDomainEvent>, NestedEventPostCommitHandler>();
        services.AddScoped<IDomainExecutionContext>(_ => new TestDomainExecutionContext(actor, timeProvider));
        services.AddScoped<IMessageBus>(_ => busTracker.CreateBus());
        services.AddDbContext<AuditRealDbContext>((sp, options) =>
        {
            ConfigureDatabase(options, _connection);
            options.ApplyDomainEventInterceptors(sp);
            options.ApplyAuditInterceptor(sp);
        });

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var outerScope = provider.CreateAsyncScope();
        var outerBus = (TrackedMessageBus)outerScope.ServiceProvider.GetRequiredService<IMessageBus>();

        // Keep an active HTTP request pointing to the outer scope so the test proves
        // DomainEventScopeContext (the fresh PostCommit scope) wins over HttpContext.RequestServices.
        httpContextAccessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = outerScope.ServiceProvider
        };

        using (DomainEventScopeContext.Use(outerScope.ServiceProvider))
        {
            var db = outerScope.ServiceProvider.GetRequiredService<AuditRealDbContext>();
            var execution = outerScope.ServiceProvider.GetRequiredService<IDomainExecutionContext>();
            await db.BeginTransactionAsync();
            db.Triggers.Add(new AuditedTriggerEntity(execution, "TRIGGER-001"));
            await db.CommitTransactionAsync();
        }

        outerBus.Published.Select(e => e.EntityDisplay).ShouldBe(["TRIGGER-001"]);

        var freshBus = busTracker.Buses.Single(b => !ReferenceEquals(b, outerBus));
        freshBus.Published.Select(e => e.EntityDisplay).ShouldBe(["FOLLOWUP-001"]);

        nestedTracker.Count.ShouldBe(0);

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AuditRealDbContext>();
        var persisted = await verifyDb.Triggers.Select(t => t.Name).OrderBy(n => n).ToListAsync();
        persisted.ShouldBe(["FOLLOWUP-001", "TRIGGER-001"]);
    }

    protected sealed class AuditRealDbContext(DbContextOptions<AuditRealDbContext> options) : DbContextBase(options)
    {
        public DbSet<AuditedTriggerEntity> Triggers => Set<AuditedTriggerEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AuditedTriggerEntity>(entity =>
            {
                entity.ToTable("audit_triggers");
                entity.Ignore(e => e.DomainEvents);
                entity.Property(e => e.Name).HasMaxLength(100);
            });
        }
    }

    [Auditable("Testing", DisplayProperty = nameof(Name))]
    protected sealed class AuditedTriggerEntity : AggregateRoot<Guid>
    {
        private AuditedTriggerEntity() { }

        public AuditedTriggerEntity(IDomainExecutionContext context, string name, bool raiseNested = false)
        {
            Id = Guid.NewGuid();
            Name = name;
            MarkCreated(context);
            AddDomainEvent(raiseNested ? new NestedDomainEvent(context, Id) : new TriggerDomainEvent(context, Id));
        }

        public string Name { get; private set; } = string.Empty;
    }

    private sealed class MutableHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class BusTracker
    {
        public List<TrackedMessageBus> Buses { get; } = [];

        public TrackedMessageBus CreateBus()
        {
            var bus = new TrackedMessageBus();
            Buses.Add(bus);
            return bus;
        }
    }

    private sealed class TrackedMessageBus : IMessageBus
    {
        public List<AuditRecordedV1> Published { get; } = [];

        public Task PublishAsync<T>(T busEvent, CancellationToken ct = default)
            where T : class, IBusEvent
        {
            if (busEvent is AuditRecordedV1 audit)
                Published.Add(audit);
            return Task.CompletedTask;
        }

        public Task SendAsync<T>(T command, CancellationToken ct = default)
            where T : class, IBusCommand => Task.CompletedTask;
    }

    private sealed class NestedEventTracker
    {
        public int Count { get; set; }
    }

    private sealed record TriggerDomainEvent(IDomainExecutionContext Context, Guid Id) : IDomainEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = Context.TimeProvider.GetUtcNow();
    }

    private sealed record NestedDomainEvent(IDomainExecutionContext Context, Guid Id) : IDomainEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = Context.TimeProvider.GetUtcNow();
    }

    private sealed class AuditingPostCommitHandler(
        AuditRealDbContext db,
        IDomainExecutionContext execution) : IDomainPostCommitHandler<TriggerDomainEvent>
    {
        public async Task Handle(TriggerDomainEvent @event, CancellationToken ct, object? data = null)
        {
            await db.BeginTransactionAsync(ct);
            db.Triggers.Add(new AuditedTriggerEntity(execution, "FOLLOWUP-001", raiseNested: true));
            await db.CommitTransactionAsync(ct);
        }
    }

    private sealed class NestedEventPostCommitHandler(NestedEventTracker tracker)
        : IDomainPostCommitHandler<NestedDomainEvent>
    {
        public Task Handle(NestedDomainEvent @event, CancellationToken ct, object? data = null)
        {
            tracker.Count++;
            return Task.CompletedTask;
        }
    }
}
