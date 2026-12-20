using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ;
using RabbitMQ.Client;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests;

/// <summary>
/// The readiness check of the broker: a broker that cannot be reached fails readiness quickly, with
/// the reason attached, instead of the probe hanging or reporting healthy.
/// </summary>
[TestFixture]
internal class RabbitMqConnectionHealthCheckTests
{
    private static HealthCheckContext Context(HealthStatus failureStatus = HealthStatus.Unhealthy) => new()
    {
        Registration = new HealthCheckRegistration("rabbitmq", _ => null!, failureStatus, ["ready"]),
    };

    // Nothing listens on port 1, so the connection is refused at once.
    private static RabbitMqConnectionHealthCheck Unreachable() => new(new ConnectionFactory
    {
        HostName = "127.0.0.1",
        Port = 1,
        RequestedConnectionTimeout = TimeSpan.FromSeconds(2),
    });

    [Test(Description = "An unreachable broker fails readiness and says why")]
    public async Task Should_BeUnhealthy_When_TheBrokerIsUnreachable()
    {
        await using var check = Unreachable();

        var result = await check.CheckHealthAsync(Context());

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldBe("RabbitMQ is unreachable");
        result.Exception.ShouldNotBeNull();
    }

    [Test(Description = "The failure status of the registration is respected")]
    public async Task Should_ReportTheRegisteredFailureStatus()
    {
        await using var check = Unreachable();

        var result = await check.CheckHealthAsync(Context(HealthStatus.Degraded));

        result.Status.ShouldBe(HealthStatus.Degraded);
    }

    [Test(Description = "AddMessaging registers RabbitMqConnectionHealthCheck as singleton so DI disposes it on shutdown")]
    public async Task Should_DisposeHealthCheck_When_ServiceProviderIsDisposed()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RabbitMq:Enabled"] = "true",
                ["RabbitMq:Host"] = "127.0.0.1",
                ["RabbitMq:Port"] = "1",
                ["RabbitMq:UserName"] = "guest",
                ["RabbitMq:Password"] = "guest",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessaging(config, "orders");

        var sp = services.BuildServiceProvider();
        var check = sp.GetRequiredService<RabbitMqConnectionHealthCheck>();

        await sp.DisposeAsync();

        // After DisposeAsync, the internal SemaphoreSlim is disposed so CheckHealthAsync throws ObjectDisposedException.
        await Should.ThrowAsync<ObjectDisposedException>(() => check.CheckHealthAsync(Context()));
    }
}
