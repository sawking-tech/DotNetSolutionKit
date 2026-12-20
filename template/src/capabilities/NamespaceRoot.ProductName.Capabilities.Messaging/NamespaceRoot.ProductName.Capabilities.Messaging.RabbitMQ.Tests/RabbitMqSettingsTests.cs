using System.ComponentModel.DataAnnotations;
using NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests;

[TestFixture]
[TestOf(typeof(RabbitMqSettings))]
[Parallelizable(ParallelScope.All)]
internal sealed class RabbitMqSettingsTests
{
    [Test(Description = "Defaults match standard AMQP port 5672 and root virtual host '/'")]
    public void Should_UseStandardDefaults_When_Constructed()
    {
        var settings = new RabbitMqSettings();

        settings.Host.ShouldBe("localhost");
        settings.Port.ShouldBe((ushort)5672);
        settings.VirtualHost.ShouldBe("/");
        settings.UserName.ShouldBe("guest");
        settings.Password.ShouldBe("guest");
    }

    [TestCase((ushort)0, false)]
    [TestCase((ushort)1, true)]
    [TestCase((ushort)5672, true)]
    [TestCase((ushort)15673, true)]
    [TestCase((ushort)65535, true)]
    public void Should_ValidatePortRange(ushort port, bool expectedValid)
    {
        var settings = new RabbitMqSettings { Port = port };
        var results = Validate(settings);

        (results.Count == 0).ShouldBe(expectedValid);
    }

    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("/", true)]
    [TestCase("orders", true)]
    public void Should_ValidateVirtualHostRequired(string virtualHost, bool expectedValid)
    {
        var settings = new RabbitMqSettings { VirtualHost = virtualHost };
        var results = Validate(settings);

        (results.Count == 0).ShouldBe(expectedValid);
    }

    [TestCase("rmq.internal", (ushort)15673, "orders-vhost", "alice", "secret")]
    [TestCase("localhost", (ushort)5672, "/", "guest", "guest")]
    public void Should_WireHostPortVirtualHostAndCredentials_IntoHealthCheckConnectionFactory(
        string host, ushort port, string virtualHost, string userName, string password)
    {
        var settings = new RabbitMqSettings
        {
            Host = host,
            Port = port,
            VirtualHost = virtualHost,
            UserName = userName,
            Password = password,
        };

        var factory = RabbitMqConnectionHealthCheck.BuildConnectionFactory(settings);

        factory.HostName.ShouldBe(host);
        factory.Port.ShouldBe(port);
        factory.VirtualHost.ShouldBe(virtualHost);
        factory.UserName.ShouldBe(userName);
        factory.Password.ShouldBe(password);
    }

    private static List<ValidationResult> Validate(RabbitMqSettings settings)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(settings, new ValidationContext(settings), results, validateAllProperties: true);
        return results;
    }
}
