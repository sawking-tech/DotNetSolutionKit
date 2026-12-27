// Part of DotNetSolutionKit (https://dotskit.sawking.tech/). MIT License, Copyright (c) 2025 Vladimir Savkin.

namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Configuration controlling startup migrations, schema verification, seeding, and optional
/// privileged migration credentials. Bound from <c>Database:Migrations</c>.
/// </summary>
public sealed class DatabaseMigrationOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Database:Migrations";

    /// <summary>Configuration key for <see cref="ApplyOnStartup"/>.</summary>
    public const string ApplyOnStartupKey = "Database:Migrations:ApplyOnStartup";

    /// <summary>Configuration key for <see cref="VerifyApplied"/>.</summary>
    public const string VerifyAppliedKey = "Database:Migrations:VerifyApplied";

    /// <summary>Configuration key for <see cref="SeedOnStartup"/>.</summary>
    public const string SeedOnStartupKey = "Database:Migrations:SeedOnStartup";

    /// <summary>Configuration key for <see cref="ConnectionString"/>.</summary>
    public const string ConnectionStringKey = "Database:Migrations:ConnectionString";

    /// <summary>
    /// When <c>true</c> (default), applies EF Core migrations, creates/claims schema metadata, and
    /// installs Hangfire schema objects at startup. Set to <c>false</c> when running with a
    /// least-privilege DML-only role after applying migrations via <c>--migrate-only</c>.
    /// </summary>
    public bool ApplyOnStartup { get; set; } = true;

    /// <summary>
    /// When <c>true</c> and <see cref="ApplyOnStartup"/> is <c>false</c>, runs a read-only check
    /// for pending EF Core migrations at startup and fails fast if any are unapplied.
    /// </summary>
    public bool VerifyApplied { get; set; }

    /// <summary>
    /// When <c>true</c> (default), executes <c>DataSeeder</c> after database initialization.
    /// </summary>
    public bool SeedOnStartup { get; set; } = true;

    /// <summary>
    /// Optional separate connection string used for schema DDL, migration locks, and EF Core
    /// migrations (for example, a privileged role or a direct/session-pooled connection bypassing
    /// PgBouncer transaction pooling).
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Returns <see cref="ConnectionString"/> when non-whitespace, otherwise
    /// <paramref name="defaultConnectionString"/>.
    /// </summary>
    public string ResolveConnectionString(string defaultConnectionString) =>
        string.IsNullOrWhiteSpace(ConnectionString) ? defaultConnectionString : ConnectionString;
}
