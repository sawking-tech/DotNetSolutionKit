using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Consumers;
using NamespaceRoot.ProductName.Common.Application.Messaging;
using NamespaceRoot.ProductName.Common.Application.Messaging.Consumers;
using NamespaceRoot.ProductName.Common.Domain;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Domain.Messaging;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;
using NamespaceRoot.ProductName.Common.Infrastructure.Security;
using NamespaceRoot.ProductName.Framework.DomainEvents;
using NamespaceRoot.ProductName.Framework.DomainEvents.Handlers;
using NamespaceRoot.ProductName.Framework.Testing;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests.Integration;

/// <summary>
/// End-to-end transactional outbox tests combining a real database (PostgreSQL or SQL Server),
/// <see cref="DbContextBase"/>, domain events, MassTransit's EF Outbox Delivery Service,
/// and a live RabbitMQ broker (<c>TEST_RABBITMQ</c>).
/// </summary>
[NonParallelizable]
public abstract class OutboxLiveDeliveryTests
{
    private static readonly TimeSpan DeliveryTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan NegativeWait = TimeSpan.FromSeconds(2);

    private string? _database;
    private string _connection = null!;

    public sealed record OutboxLiveEventV1(Guid Id, DateTimeOffset OccurredOnUtc, string Code) : IBusEvent;

    public sealed record LiveItemCreated(IDomainExecutionContext Context, Guid Id, string Code) : IDomainEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = Context.TimeProvider.GetUtcNow();
    }

    public sealed record LiveItemConsumed(IDomainExecutionContext Context, Guid Id, string Code) : IDomainEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = Context.TimeProvider.GetUtcNow();
    }

    public sealed class LiveItem : AggregateRoot<Guid>
    {
        private LiveItem() { }

        public static LiveItem CreatePrimary(IDomainExecutionContext context, string code)
        {
            var item = new LiveItem { Id = Guid.NewGuid(), Code = code };
            item.AddDomainEvent(new LiveItemCreated(context, item.Id, code));
            return item;
        }

        public static LiveItem CreateCompanion(string code) => new() { Id = Guid.NewGuid(), Code = code };

        public static LiveItem CreateConsumed(IDomainExecutionContext context, string code)
        {
            var item = new LiveItem { Id = Guid.NewGuid(), Code = code };
            item.AddDomainEvent(new LiveItemConsumed(context, item.Id, code));
            return item;
        }

        public string Code { get; private set; } = string.Empty;
    }

    public sealed class OutboxLiveDb(DbContextOptions<OutboxLiveDb> options) : DbContextBase(options)
    {
        public DbSet<LiveItem> Items => Set<LiveItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.AddTransactionalOutbox("orders");
            modelBuilder.Entity<LiveItem>(entity =>
            {
                entity.ToTable("live_items", "orders");
                entity.Ignore(e => e.DomainEvents);
                entity.Property(e => e.Code).HasMaxLength(120);
            });
        }
    }

    public sealed class Probe
    {
        public List<string> ConsumerPhases { get; } = [];
        public TaskCompletionSource<CapturedConsumption> Consumed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> ConsumerPostCommit { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed record CapturedConsumption(
        Guid EventId,
        string Code,
        bool HasAmbientScope,
        Guid ActorUserId,
        string? ActorLogin);

    public sealed class LiveItemCreatedPreSaveHandler(
        OutboxLiveDb db,
        IMessageBus bus,
        IDomainExecutionContext execution) : IDomainPreSaveHandler<LiveItemCreated>
    {
        public async Task Handle(LiveItemCreated e, CancellationToken ct, object? data = null)
        {
            db.Items.Add(LiveItem.CreateCompanion($"companion-{e.Code}"));
            await bus.PublishAsync(new OutboxLiveEventV1(e.Id, execution.TimeProvider.GetUtcNow(), e.Code), ct);
        }
    }

    public sealed class LiveItemConsumedPreSaveHandler(Probe probe) : IDomainPreSaveHandler<LiveItemConsumed>
    {
        public Task Handle(LiveItemConsumed e, CancellationToken ct, object? data = null)
        {
            lock (probe.ConsumerPhases)
                probe.ConsumerPhases.Add("pre-save");
            return Task.CompletedTask;
        }
    }

    public sealed class LiveItemConsumedPostCommitHandler(Probe probe) : IDomainPostCommitHandler<LiveItemConsumed>
    {
        public Task Handle(LiveItemConsumed e, CancellationToken ct, object? data = null)
        {
            lock (probe.ConsumerPhases)
                probe.ConsumerPhases.Add("post-commit");
            probe.ConsumerPostCommit.TrySetResult(true);
            return Task.CompletedTask;
        }
    }

    public sealed class OutboxLiveEventV1Consumer(
        ILogger<OutboxLiveEventV1Consumer> logger,
        OutboxLiveDb db,
        IDomainExecutionContext execution,
        IUserContext userContext,
        Probe probe) : BusEventConsumer<OutboxLiveEventV1>(logger)
    {
        protected override async Task HandleAsync(IMessageContext<OutboxLiveEventV1> context)
        {
            var hasAmbientScope = DomainEventScopeContext.Current is not null;
            var actorUserId = userContext.UserId;
            var actorLogin = userContext.Login;

            await db.BeginTransactionAsync();
            db.Items.Add(LiveItem.CreateConsumed(execution, $"consumer-{context.Message.Code}"));
            await db.CommitTransactionAsync();

            probe.Consumed.TrySetResult(new CapturedConsumption(
                context.Message.Id,
                context.Message.Code,
                hasAmbientScope,
                actorUserId,
                actorLogin));
        }
    }

    [SetUp]
    public async Task CreateDatabase()
    {
        _ = RabbitMqTestSettings.Read();
        var name = $"outbox_live_{Guid.NewGuid():N}";
        _connection = await CreateDatabaseAsync(name);
        _database = name;

        var options = new DbContextOptionsBuilder<OutboxLiveDb>()
            .UseSolutionDatabase(_connection)
            .Options;
        await using var db = new OutboxLiveDb(options);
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

    [Test(Description = "Committing an aggregate whose PreSave writes a companion row and publishes via IMessageBus delivers through the real outbox to live RabbitMQ and triggers consumer PreSave and PostCommit")]
    public async Task Should_DeliverOutboxMessageEndToEnd_AndTriggerConsumerDomainEvents()
    {
        var rabbitSettings = RabbitMqTestSettings.Read();
        var probe = new Probe();
        var servicePrefix = $"outbox-live-{Guid.NewGuid():N}";
        var actorId = Guid.NewGuid();
        var actor = new UserContextMock(actorId.ToString(), login: "outbox-actor@example.com");

        using var host = BuildHost(rabbitSettings, servicePrefix, probe);
        await host.StartAsync();
        try
        {
            const string code = "order-42";
            Guid primaryId;
            await using (var scope = host.Services.CreateAsyncScope())
            {
                using (DomainEventScopeContext.Use(scope.ServiceProvider))
                using (JobActorContext.Use(actor))
                {
                    var db = scope.ServiceProvider.GetRequiredService<OutboxLiveDb>();
                    var execution = scope.ServiceProvider.GetRequiredService<IDomainExecutionContext>();
                    await db.BeginTransactionAsync();
                    var primary = LiveItem.CreatePrimary(execution, code);
                    primaryId = primary.Id;
                    db.Items.Add(primary);
                    await db.CommitTransactionAsync();
                }
            }

            var consumed = await probe.Consumed.Task.WaitAsync(DeliveryTimeout);
            await probe.ConsumerPostCommit.Task.WaitAsync(DeliveryTimeout);

            consumed.EventId.ShouldBe(primaryId);
            consumed.Code.ShouldBe(code);
            consumed.HasAmbientScope.ShouldBeTrue();
            consumed.ActorUserId.ShouldBe(actorId);
            consumed.ActorLogin.ShouldBe("outbox-actor@example.com");

            lock (probe.ConsumerPhases)
                probe.ConsumerPhases.ShouldBe(["pre-save", "post-commit"]);

            await using var verifyScope = host.Services.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<OutboxLiveDb>();
            var codes = await verifyDb.Items.Select(i => i.Code).OrderBy(c => c).ToListAsync();
            codes.ShouldBe(["companion-order-42", "consumer-order-42", "order-42"]);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test(Description = "Rolling back a transaction that published via IMessageBus leaves zero outbox rows and never delivers to RabbitMQ")]
    public async Task Should_LeaveZeroOutboxRowsAndDeliverNothing_When_TransactionRollsBack()
    {
        var rabbitSettings = RabbitMqTestSettings.Read();
        var probe = new Probe();
        var servicePrefix = $"outbox-rb-{Guid.NewGuid():N}";
        var actor = new UserContextMock(Guid.NewGuid().ToString(), login: "rollback-actor@example.com");

        using var host = BuildHost(rabbitSettings, servicePrefix, probe);
        await host.StartAsync();
        try
        {
            await using (var scope = host.Services.CreateAsyncScope())
            {
                using (DomainEventScopeContext.Use(scope.ServiceProvider))
                using (JobActorContext.Use(actor))
                {
                    var db = scope.ServiceProvider.GetRequiredService<OutboxLiveDb>();
                    var execution = scope.ServiceProvider.GetRequiredService<IDomainExecutionContext>();
                    await db.BeginTransactionAsync();
                    db.Items.Add(LiveItem.CreatePrimary(execution, "rolled-back"));
                    await db.SaveChangesAsync();
                    // Verify the outbox row was genuinely written inside the transaction before rolling back.
                    (await db.Set<OutboxMessage>().CountAsync()).ShouldBe(1);
                    await db.RollbackTransactionAsync();
                }
            }

            await using (var verifyScope = host.Services.CreateAsyncScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<OutboxLiveDb>();
                (await verifyDb.Set<OutboxMessage>().CountAsync()).ShouldBe(0);
                (await verifyDb.Items.CountAsync()).ShouldBe(0);
            }

            var completed = await Task.WhenAny(probe.Consumed.Task, Task.Delay(NegativeWait));
            completed.ShouldNotBeSameAs(probe.Consumed.Task);
            probe.Consumed.Task.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private IHost BuildHost(RabbitMqSettings rabbitSettings, string servicePrefix, Probe probe)
    {
        var configuration = RabbitMqTestSettings.ToConfiguration(rabbitSettings, purgeOnStartup: true);
        return Host.CreateDefaultBuilder()
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .ConfigureServices(services =>
            {
                services.AddSingleton(TimeProvider.System);
                services.AddExecutionContext();
                services.AddSingleton(probe);
                services.AddDomainEventCore();
                services.AddDomainEventPersistence();
                services.AddScoped<IDomainPreSaveHandler<LiveItemCreated>, LiveItemCreatedPreSaveHandler>();
                services.AddScoped<IDomainPreSaveHandler<LiveItemConsumed>, LiveItemConsumedPreSaveHandler>();
                services.AddScoped<IDomainPostCommitHandler<LiveItemConsumed>, LiveItemConsumedPostCommitHandler>();
                services.AddSolutionDatabasePersistence<OutboxLiveDb>();
                services.AddDbContext<OutboxLiveDb>((sp, options) =>
                {
                    ConfigureDatabase(options, _connection);
                    options.ApplyDomainEventInterceptors(sp);
                });
                services.AddMessaging<OutboxLiveDb>(configuration, servicePrefix, typeof(OutboxLiveDeliveryTests).Assembly);
            })
            .Build();
    }
}
