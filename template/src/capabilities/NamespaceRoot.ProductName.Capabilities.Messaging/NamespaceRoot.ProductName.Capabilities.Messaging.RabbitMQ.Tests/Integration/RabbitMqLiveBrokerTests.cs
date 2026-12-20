using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Consumers;
using NamespaceRoot.ProductName.Common.Application.Messaging;
using NamespaceRoot.ProductName.Common.Application.Messaging.Consumers;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Messaging;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;
using NamespaceRoot.ProductName.Common.Infrastructure.Security;
using NamespaceRoot.ProductName.Common.Tests;
using NamespaceRoot.ProductName.Framework.Observability;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests.Integration;

/// <summary>
/// Live broker integration tests against a real RabbitMQ server (<c>TEST_RABBITMQ</c>).
/// Runs under both <c>rabbitmq:direct</c> and <c>rabbitmq:outbox</c>.
/// </summary>
[TestFixture]
[Category(TestCategories.Integration)]
public sealed class RabbitMqLiveBrokerTests
{
    private static readonly TimeSpan DeliveryTimeout = TimeSpan.FromSeconds(20);

    public sealed record LiveBrokerEventV1(Guid Id, DateTimeOffset OccurredOnUtc, string Payload) : IBusEvent;
    public sealed record LiveBrokerCommandV1(Guid Id, DateTimeOffset OccurredOnUtc, string Payload) : IBusCommand;

    public sealed record CapturedMessage(
        Guid MessageId,
        string Payload,
        bool HasAmbientDomainEventScope,
        Guid ActorUserId,
        string? ActorLogin,
        Guid? ActorTenantId,
        string? CorrelationId);

    public sealed class Probe
    {
        public TaskCompletionSource<CapturedMessage> EventReceived { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<CapturedMessage> CommandReceived { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed class LiveBrokerEventV1Consumer(
        ILogger<LiveBrokerEventV1Consumer> logger,
        IUserContext userContext,
        Probe probe) : BusEventConsumer<LiveBrokerEventV1>(logger)
    {
        protected override Task HandleAsync(IMessageContext<LiveBrokerEventV1> context)
        {
            probe.EventReceived.TrySetResult(new CapturedMessage(
                context.Message.Id,
                context.Message.Payload,
                DomainEventScopeContext.Current is not null,
                userContext.UserId,
                userContext.Login,
                userContext.TenantId,
                Correlation.Current));
            return Task.CompletedTask;
        }
    }

    // Class name intentionally matches '{CommandTypeName}Consumer' per ValidateCommandConsumerNames.
    public sealed class LiveBrokerCommandV1Consumer(
        ILogger<LiveBrokerCommandV1Consumer> logger,
        IUserContext userContext,
        Probe probe) : BusCommandConsumer<LiveBrokerCommandV1>(logger)
    {
        protected override Task HandleAsync(IMessageContext<LiveBrokerCommandV1> context)
        {
            probe.CommandReceived.TrySetResult(new CapturedMessage(
                context.Message.Id,
                context.Message.Payload,
                DomainEventScopeContext.Current is not null,
                userContext.UserId,
                userContext.Login,
                userContext.TenantId,
                Correlation.Current));
            return Task.CompletedTask;
        }
    }

    [Test(Description = "RabbitMqConnectionHealthCheck reports Healthy against live RabbitMQ on custom port and Unhealthy on an unreachable port")]
    public async Task Should_ReportHealthyOnLiveBroker_AndUnhealthyOnUnreachablePort()
    {
        var settings = RabbitMqTestSettings.Read();
        var registration = new HealthCheckRegistration("rabbitmq", _ => null!, HealthStatus.Unhealthy, ["ready"]);
        var context = new HealthCheckContext { Registration = registration };

        await using var healthyCheck = new RabbitMqConnectionHealthCheck(settings);
        var healthy = await healthyCheck.CheckHealthAsync(context);
        healthy.Status.ShouldBe(HealthStatus.Healthy);

        var unreachableSettings = new RabbitMqSettings
        {
            Enabled = true,
            Host = "127.0.0.1",
            Port = 1,
            VirtualHost = settings.VirtualHost,
            UserName = settings.UserName,
            Password = settings.Password,
        };
        await using var unhealthyCheck = new RabbitMqConnectionHealthCheck(unreachableSettings);
        var unhealthy = await unhealthyCheck.CheckHealthAsync(context);
        unhealthy.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Test(Description = "Publishing an IBusEvent over live RabbitMQ delivers it to BusEventConsumer with ambient DomainEventScopeContext and restored IUserContext actor")]
    public async Task Should_DeliverBusEvent_WithRestoredActorAndAmbientScope()
    {
        var settings = RabbitMqTestSettings.Read();
        var probe = new Probe();
        var actorId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var actor = new UserContextMock(actorId.ToString(), login: "event-actor@example.com") { TenantId = tenantId };
        var correlationId = $"corr-evt-{Guid.NewGuid():N}";
        var servicePrefix = $"rmq-evt-{Guid.NewGuid():N}";

        using var host = BuildHost(settings, servicePrefix, probe);
        await host.StartAsync();
        try
        {
            var eventId = Guid.NewGuid();
            await using (var scope = host.Services.CreateAsyncScope())
            {
                using (Correlation.Use(correlationId))
                using (JobActorContext.Use(actor))
                {
                    var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
                    await bus.PublishAsync(new LiveBrokerEventV1(eventId, DateTimeOffset.UtcNow, "hello-event"));
                }
            }

            var captured = await probe.EventReceived.Task.WaitAsync(DeliveryTimeout);
            captured.MessageId.ShouldBe(eventId);
            captured.Payload.ShouldBe("hello-event");
            captured.HasAmbientDomainEventScope.ShouldBeTrue();
            captured.ActorUserId.ShouldBe(actorId);
            captured.ActorLogin.ShouldBe("event-actor@example.com");
            captured.ActorTenantId.ShouldBe(tenantId);
            captured.CorrelationId.ShouldBe(correlationId);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Test(Description = "Sending an IBusCommand over live RabbitMQ delivers it to BusCommandConsumer with ambient DomainEventScopeContext and restored IUserContext actor")]
    [NonParallelizable]
    public async Task Should_DeliverBusCommand_WithRestoredActorAndAmbientScope()
    {
        var settings = RabbitMqTestSettings.Read();
        var probe = new Probe();
        var actorId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var actor = new UserContextMock(actorId.ToString(), login: "cmd-actor@example.com") { TenantId = tenantId };
        var correlationId = $"corr-cmd-{Guid.NewGuid():N}";
        var servicePrefix = $"rmq-cmd-{Guid.NewGuid():N}";

        using var host = BuildHost(settings, servicePrefix, probe);
        await host.StartAsync();
        try
        {
            var commandId = Guid.NewGuid();
            var queueName = new KebabCaseEndpointNameFormatter(false).Message<LiveBrokerCommandV1>();
            await using (var scope = host.Services.CreateAsyncScope())
            {
                using (Correlation.Use(correlationId))
                using (JobActorContext.Use(actor))
                {
                    var bus = (MassTransitMessageBus)scope.ServiceProvider.GetRequiredService<IMessageBus>();
                    await bus.SendAsync(
                        new LiveBrokerCommandV1(commandId, DateTimeOffset.UtcNow, "hello-command"),
                        new Uri($"queue:{queueName}"));
                }
            }

            var captured = await probe.CommandReceived.Task.WaitAsync(DeliveryTimeout);
            captured.MessageId.ShouldBe(commandId);
            captured.Payload.ShouldBe("hello-command");
            captured.HasAmbientDomainEventScope.ShouldBeTrue();
            captured.ActorUserId.ShouldBe(actorId);
            captured.ActorLogin.ShouldBe("cmd-actor@example.com");
            captured.ActorTenantId.ShouldBe(tenantId);
            captured.CorrelationId.ShouldBe(correlationId);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private static IHost BuildHost(RabbitMqSettings settings, string servicePrefix, Probe probe)
    {
        var configuration = RabbitMqTestSettings.ToConfiguration(settings, purgeOnStartup: true);
        return Host.CreateDefaultBuilder()
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .ConfigureServices(services =>
            {
                services.AddSingleton(TimeProvider.System);
                services.AddExecutionContext();
                services.AddSingleton(probe);
                services.AddMessaging(configuration, servicePrefix, typeof(RabbitMqLiveBrokerTests).Assembly);
            })
            .Build();
    }
}
