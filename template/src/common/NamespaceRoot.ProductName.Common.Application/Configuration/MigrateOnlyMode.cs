// Part of DotNetSolutionKit (https://dotskit.sawking.tech/). MIT License, Copyright (c) 2025 Vladimir Savkin.

using Microsoft.Extensions.Configuration;

namespace NamespaceRoot.ProductName.Common.Application.Configuration;

/// <summary>
/// Runs a service purely to apply schema guard metadata, EF Core migrations, optional Hangfire
/// schema installation, and seeding, then exits without binding HTTP or starting background workers.
/// </summary>
public static class MigrateOnlyMode
{
    public const string Flag = "--migrate-only";
    public const string ActiveKey = "Database:Migrations:MigrateOnly";
    public const string HangfireRequestedKey = "Database:Migrations:InstallHangfireSchema";

    private static readonly string[] DisabledSwitches =
    [
        DependencySwitches.JobsKey,
        DependencySwitches.BusKey,
        "ClickHouse:Enabled",
        "MongoDB:Enabled",
        "S3:Enabled",
    ];

    /// <summary>Whether <c>--migrate-only</c> was passed on the command line.</summary>
    public static bool IsEnabled(string[]? args) =>
        args is not null && args.Any(a => string.Equals(a, Flag, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <see cref="AddMigrateOnlyOverrides"/> activated migrate-only mode in configuration.</summary>
    public static bool IsActive(IConfiguration configuration) =>
        configuration.GetValue(ActiveKey, defaultValue: false);

    /// <summary>
    /// Whether Hangfire was enabled in the base configuration before migrate-only mode disabled the
    /// background job server, indicating that its schema objects should still be installed.
    /// </summary>
    public static bool ShouldInstallHangfireSchema(IConfiguration configuration) =>
        configuration.GetValue(HangfireRequestedKey, defaultValue: false);

    /// <summary>
    /// Captures whether Hangfire was enabled in the base configuration, marks migrate-only mode
    /// active, and disables broker/storage/analytics/worker switches so a migration job needs no
    /// unrelated connectivity or dashboard credentials.
    /// </summary>
    public static IConfigurationBuilder AddMigrateOnlyOverrides(this IConfigurationBuilder builder, string[]? args)
    {
        if (!IsEnabled(args))
        {
            return builder.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [ActiveKey] = "false",
            });
        }

        bool hangfireRequested;
        if (builder is IConfiguration existing)
        {
            hangfireRequested = existing.GetValue(DependencySwitches.JobsKey, defaultValue: true);
        }
        else
        {
            var baseConfig = builder.Build();
            using (baseConfig as IDisposable)
                hangfireRequested = baseConfig.GetValue(DependencySwitches.JobsKey, defaultValue: true);
        }

        var overrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [ActiveKey] = "true",
            [HangfireRequestedKey] = hangfireRequested ? "true" : "false",
        };
        foreach (var key in DisabledSwitches)
            overrides[key] = "false";

        return builder.AddInMemoryCollection(overrides);
    }
}
