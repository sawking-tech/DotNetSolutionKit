using Microsoft.Extensions.Configuration;
using NamespaceRoot.ProductName.Framework.Testing;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests.Integration;

/// <summary>
/// Reads the live RabbitMQ broker settings from <c>TEST_RABBITMQ</c>, skipping the test when unset.
/// </summary>
internal static class RabbitMqTestSettings
{
    public const string Variable = "TEST_RABBITMQ";

    public static RabbitMqSettings Read()
    {
        var raw = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(raw))
            TestSkip.Because($"{Variable} is not set: no RabbitMQ to run integration tests against.");

        var settings = new RabbitMqSettings { Enabled = true };
        foreach (var pair in raw!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx <= 0)
                continue;

            var key = pair[..idx].Trim();
            var value = pair[(idx + 1)..].Trim();
            switch (key.ToLowerInvariant())
            {
                case "host":
                    settings.Host = value;
                    break;
                case "port":
                    settings.Port = ushort.Parse(value);
                    break;
                case "virtualhost":
                    settings.VirtualHost = value;
                    break;
                case "username":
                    settings.UserName = value;
                    break;
                case "password":
                    settings.Password = value;
                    break;
            }
        }

        return settings;
    }

    public static IConfiguration ToConfiguration(RabbitMqSettings settings, bool purgeOnStartup = true) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{RabbitMqSettings.SectionName}:Enabled"] = "true",
                [$"{RabbitMqSettings.SectionName}:Host"] = settings.Host,
                [$"{RabbitMqSettings.SectionName}:Port"] = settings.Port.ToString(),
                [$"{RabbitMqSettings.SectionName}:VirtualHost"] = settings.VirtualHost,
                [$"{RabbitMqSettings.SectionName}:UserName"] = settings.UserName,
                [$"{RabbitMqSettings.SectionName}:Password"] = settings.Password,
                [$"{RabbitMqSettings.SectionName}:PurgeOnStartup"] = purgeOnStartup ? "true" : "false",
                [$"{RabbitMqSettings.SectionName}:RetryLimit"] = "1",
                [$"{RabbitMqSettings.SectionName}:RetryInitialIntervalSeconds"] = "1",
                [$"{RabbitMqSettings.SectionName}:RetryIntervalIncrementSeconds"] = "1",
            })
            .Build();
}
