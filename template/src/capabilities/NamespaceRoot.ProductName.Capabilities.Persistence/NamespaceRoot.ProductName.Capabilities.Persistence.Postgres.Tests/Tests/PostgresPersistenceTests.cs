using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NamespaceRoot.ProductName.Common.Domain.Specifications;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres.Tests.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class PostgresPersistenceTests
{
    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options);

    [Test]
    public void ProviderName_is_postgres()
    {
        PostgresPersistence.ProviderName.ShouldBe("postgres");
        PostgresPersistence.DesignTimeConnectionString.ShouldNotBeNullOrWhiteSpace();
        PostgresPersistence.DesignTimeConnectionString.ShouldNotContain("Password", Case.Insensitive);
    }

    [TestCase(
        "Host=db.internal;Port=5433;Database=orders;Username=app;Password=super-secret-value",
        "db.internal:5433/orders as app",
        "super-secret-value")]
    [TestCase(
        "Host=localhost;Database=orders;Password=hidden-pass",
        "localhost:5432/orders as (no user)",
        "hidden-pass")]
    [TestCase(
        "Host=localhost;Database=orders;Username=;Password=empty-user-secret",
        "localhost:5432/orders as (no user)",
        "empty-user-secret")]
    [TestCase(
        "not-a-valid-connection-string;Password=leaked-secret",
        "(invalid connection string)",
        "leaked-secret")]
    public void DescribeTarget_formats_endpoint_without_leaking_password(
        string connectionString, string expected, string secret)
    {
        var described = PostgresPersistence.DescribeTarget(connectionString);

        described.ShouldBe(expected);
        described.ShouldNotContain(secret);
    }

    [TestCase(typeof(IDbErrorClassifier), typeof(PostgresErrorClassifier), ServiceLifetime.Singleton)]
    [TestCase(typeof(IMigrationLock), typeof(PostgresMigrationLock), ServiceLifetime.Singleton)]
    [TestCase(typeof(IOutboxStatsDialect), typeof(PostgresOutboxStatsDialect), ServiceLifetime.Singleton)]
    [TestCase(typeof(ICaseInsensitiveSearch), typeof(PostgresCaseInsensitiveSearch), ServiceLifetime.Scoped)]
    [TestCase(typeof(IShortIdGenerator), typeof(PostgresShortIdGenerator<TestDbContext>), ServiceLifetime.Scoped)]
    public void AddPostgresPersistence_registers_expected_service_and_lifetime(
        Type serviceType, Type expectedImplementation, ServiceLifetime expectedLifetime)
    {
        var services = new ServiceCollection();
        services.AddDbContext<TestDbContext>(options =>
            options.UsePostgresDatabase(PostgresPersistence.DesignTimeConnectionString));
        services.AddPostgresPersistence<TestDbContext>();
        services.AddPostgresPersistence<TestDbContext>();

        services.First(d => d.ServiceType == serviceType).Lifetime.ShouldBe(expectedLifetime);

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var scope = provider.CreateScope();

        var resolved = scope.ServiceProvider.GetRequiredService(serviceType);
        resolved.ShouldBeOfType(expectedImplementation);
        provider.GetServices<IDbErrorClassifier>().Count().ShouldBe(1);
    }

    [Test]
    public void PostgresErrorClassifier_returns_false_for_unrelated_exceptions()
    {
        var classifier = new PostgresErrorClassifier();

        classifier.IsUniqueViolation(new InvalidOperationException("boom")).ShouldBeFalse();
        classifier.IsUniqueViolation(new DbUpdateException("save failed", new InvalidOperationException("other"))).ShouldBeFalse();
    }
}
