// Part of DotNetSolutionKit (https://dotskit.sawking.tech/). MIT License, Copyright (c) 2025 Vladimir Savkin.

using Microsoft.Extensions.Configuration;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Common.Application.Configuration;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

namespace NamespaceRoot.ProductName.Common.Tests.Tests.Persistence;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class DatabaseMigrationOptionsTests
{
    [Test]
    public void Defaults_preserve_automatic_startup_migrations_and_seeding()
    {
        var options = new DatabaseMigrationOptions();

        options.ApplyOnStartup.ShouldBeTrue();
        options.VerifyApplied.ShouldBeFalse();
        options.SeedOnStartup.ShouldBeTrue();
        options.ConnectionString.ShouldBeNull();
    }

    [TestCase(null, "Host=default;Database=app")]
    [TestCase("", "Host=default;Database=app")]
    [TestCase("   ", "Host=default;Database=app")]
    [TestCase("Host=migrator;Database=app", "Host=migrator;Database=app")]
    public void ResolveConnectionString_prefers_non_whitespace_override(string? configured, string expected)
    {
        var options = new DatabaseMigrationOptions { ConnectionString = configured };

        options.ResolveConnectionString("Host=default;Database=app").ShouldBe(expected);
    }

    [TestCase(new[] { "--migrate-only" }, true)]
    [TestCase(new[] { "--MIGRATE-ONLY" }, true)]
    [TestCase(new[] { "--urls", "http://localhost:8080", "--migrate-only" }, true)]
    [TestCase(new[] { "--schema-only" }, false)]
    [TestCase(new string[0], false)]
    [TestCase(null, false)]
    public void MigrateOnlyMode_IsEnabled_matches_flag_case_insensitively(string[]? args, bool expected)
    {
        MigrateOnlyMode.IsEnabled(args).ShouldBe(expected);
    }

    [TestCase(null, true)]
    [TestCase("true", true)]
    [TestCase("false", false)]
    public void AddMigrateOnlyOverrides_captures_hangfire_setting_and_disables_unrelated_switches(
        string? configuredHangfireEnabled,
        bool expectedInstallHangfire)
    {
        var initial = new Dictionary<string, string?>
        {
            [DependencySwitches.BusKey] = "true",
            ["ClickHouse:Enabled"] = "true",
            ["MongoDB:Enabled"] = "true",
            ["S3:Enabled"] = "true",
        };
        if (configuredHangfireEnabled is not null)
            initial[DependencySwitches.JobsKey] = configuredHangfireEnabled;

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(initial)
            .AddMigrateOnlyOverrides(["--migrate-only"])
            .Build();

        MigrateOnlyMode.IsActive(config).ShouldBeTrue();
        MigrateOnlyMode.ShouldInstallHangfireSchema(config).ShouldBe(expectedInstallHangfire);
        config.GetValue(DependencySwitches.JobsKey, defaultValue: true).ShouldBeFalse();
        config.GetValue(DependencySwitches.BusKey, defaultValue: true).ShouldBeFalse();
        config.GetValue("ClickHouse:Enabled", defaultValue: true).ShouldBeFalse();
        config.GetValue("MongoDB:Enabled", defaultValue: true).ShouldBeFalse();
        config.GetValue("S3:Enabled", defaultValue: true).ShouldBeFalse();
    }

    [Test]
    public void AddMigrateOnlyOverrides_forces_inactive_without_cli_flag()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [MigrateOnlyMode.ActiveKey] = "true",
                [DependencySwitches.JobsKey] = "true",
                [DependencySwitches.BusKey] = "true",
            })
            .AddMigrateOnlyOverrides([])
            .Build();

        MigrateOnlyMode.IsActive(config).ShouldBeFalse();
        MigrateOnlyMode.ShouldInstallHangfireSchema(config).ShouldBeFalse();
        config.GetValue(DependencySwitches.JobsKey, defaultValue: false).ShouldBeTrue();
        config.GetValue(DependencySwitches.BusKey, defaultValue: false).ShouldBeTrue();
    }

    [TestCase("Host=db.local;Port=5432;Database=orders;Username=migrator;Password=super-secret-pw", "db.local:5432/orders as migrator", "super-secret-pw")]
    [TestCase("Data Source=sql.local,1433;Initial Catalog=orders;User ID=sa;Pwd=another-secret", "sql.local,1433/orders as sa", "another-secret")]
    [TestCase("not-a-connection-string", "(invalid connection string)", "not-a-connection")]
    public void DescribeConnectionTarget_extracts_target_without_exposing_password(
        string connectionString,
        string expectedTarget,
        string forbiddenSubstring)
    {
        var description = MigrationRunner.DescribeConnectionTarget(connectionString);

        description.ShouldBe(expectedTarget);
        description.ShouldNotContain(forbiddenSubstring);
    }
}
