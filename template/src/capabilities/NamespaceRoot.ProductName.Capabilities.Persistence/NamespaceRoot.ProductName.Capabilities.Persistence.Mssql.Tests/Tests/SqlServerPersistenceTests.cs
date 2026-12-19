using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NamespaceRoot.ProductName.Common.Domain.Specifications;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql.Tests.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class SqlServerPersistenceTests
{
    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options);

    [Test]
    public void ProviderName_is_sqlserver()
    {
        SqlServerPersistence.ProviderName.ShouldBe("sqlserver");
        SqlServerPersistence.DesignTimeConnectionString.ShouldNotBeNullOrWhiteSpace();
        SqlServerPersistence.DesignTimeConnectionString.ShouldNotContain("Password", Case.Insensitive);
    }

    [TestCase(
        "Server=db.internal,1433;Database=orders;User Id=app;Password=super-secret-value;TrustServerCertificate=true",
        "db.internal,1433/orders as app",
        "super-secret-value")]
    [TestCase(
        "Server=db.internal,1433;Database=orders;Uid=app;Pwd=pwd-secret-value;TrustServerCertificate=true",
        "db.internal,1433/orders as app",
        "pwd-secret-value")]
    [TestCase(
        "Server=localhost;Database=orders;User Id=;Integrated Security=true",
        "localhost/orders as (integrated)",
        "Password")]
    [TestCase(
        "Server=localhost;Database=orders;Integrated Security=true",
        "localhost/orders as (integrated)",
        "Password")]
    [TestCase(
        "not-a-valid-connection-string;Password=leaked-secret",
        "(invalid connection string)",
        "leaked-secret")]
    public void DescribeTarget_formats_endpoint_without_leaking_password(
        string connectionString, string expected, string forbidden)
    {
        var described = SqlServerPersistence.DescribeTarget(connectionString);

        described.ShouldBe(expected);
        described.ShouldNotContain(forbidden, Case.Insensitive);
    }

    [TestCase(typeof(IDbErrorClassifier), typeof(SqlServerErrorClassifier), ServiceLifetime.Singleton)]
    [TestCase(typeof(IMigrationLock), typeof(SqlServerMigrationLock), ServiceLifetime.Singleton)]
    [TestCase(typeof(IOutboxStatsDialect), typeof(SqlServerOutboxStatsDialect), ServiceLifetime.Singleton)]
    [TestCase(typeof(ICaseInsensitiveSearch), typeof(SqlServerCaseInsensitiveSearch), ServiceLifetime.Scoped)]
    [TestCase(typeof(IShortIdGenerator), typeof(SqlServerShortIdGenerator<TestDbContext>), ServiceLifetime.Scoped)]
    public void AddSqlServerPersistence_registers_expected_service_and_lifetime(
        Type serviceType, Type expectedImplementation, ServiceLifetime expectedLifetime)
    {
        var services = new ServiceCollection();
        services.AddDbContext<TestDbContext>(options =>
            options.UseSqlServerDatabase(SqlServerPersistence.DesignTimeConnectionString));
        services.AddSqlServerPersistence<TestDbContext>();
        services.AddSqlServerPersistence<TestDbContext>();

        services.First(d => d.ServiceType == serviceType).Lifetime.ShouldBe(expectedLifetime);

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var scope = provider.CreateScope();

        var resolved = scope.ServiceProvider.GetRequiredService(serviceType);
        resolved.ShouldBeOfType(expectedImplementation);
        provider.GetServices<IDbErrorClassifier>().Count().ShouldBe(1);
    }

    [Test]
    public void SqlServerErrorClassifier_returns_false_for_unrelated_exceptions()
    {
        var classifier = new SqlServerErrorClassifier();

        classifier.IsUniqueViolation(new InvalidOperationException("boom")).ShouldBeFalse();
        classifier.IsUniqueViolation(new DbUpdateException("save failed", new InvalidOperationException("other"))).ShouldBeFalse();
    }
}
