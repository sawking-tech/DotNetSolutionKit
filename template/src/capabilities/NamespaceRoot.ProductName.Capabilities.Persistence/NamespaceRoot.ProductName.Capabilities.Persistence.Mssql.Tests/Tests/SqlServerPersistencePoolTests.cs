using Microsoft.Data.SqlClient;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql.Tests.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class SqlServerPersistencePoolTests
{
    [Test]
    public void ApplyPoolOptions_applies_resolved_defaults_and_application_name()
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared }.Resolve();

        var shaped = SqlServerPersistence.ApplyPoolOptions(
            "Server=localhost;Database=orders;TrustServerCertificate=true",
            pool,
            "My.Orders.Service");

        var builder = new SqlConnectionStringBuilder(shaped);
        builder.MaxPoolSize.ShouldBe(20);
        builder.MinPoolSize.ShouldBe(0);
        builder.ConnectTimeout.ShouldBe(5);
        builder.CommandTimeout.ShouldBe(30);
        builder.ApplicationName.ShouldBe("My.Orders.Service");
    }

    [TestCase("Max Pool Size=42", 42)]
    [TestCase("max pool size=31", 31)]
    public void ApplyPoolOptions_preserves_explicit_max_pool_size(string fragment, int expected)
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared }.Resolve();
        var shaped = SqlServerPersistence.ApplyPoolOptions($"Server=localhost;Database=orders;{fragment}", pool, "Orders");

        new SqlConnectionStringBuilder(shaped).MaxPoolSize.ShouldBe(expected);
    }

    [TestCase("Connect Timeout=11", 11)]
    [TestCase("Connection Timeout=13", 13)]
    [TestCase("Timeout=17", 17)]
    public void ApplyPoolOptions_preserves_explicit_connect_timeout_aliases(string fragment, int expected)
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Dedicated }.Resolve();
        var shaped = SqlServerPersistence.ApplyPoolOptions($"Server=localhost;Database=orders;{fragment}", pool, "Orders");

        new SqlConnectionStringBuilder(shaped).ConnectTimeout.ShouldBe(expected);
    }

    [TestCase("Application Name=custom-app", "custom-app")]
    [TestCase("App=short-alias", "short-alias")]
    public void ApplyPoolOptions_preserves_explicit_application_name_aliases(string fragment, string expected)
    {
        var pool = new DatabasePoolOptions().Resolve();
        var shaped = SqlServerPersistence.ApplyPoolOptions($"Server=localhost;Database=orders;{fragment}", pool, "Orders");

        new SqlConnectionStringBuilder(shaped).ApplicationName.ShouldBe(expected);
    }

    [Test]
    public void ApplyPoolOptions_preserves_explicit_min_pool_size_and_command_timeout()
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Dedicated }.Resolve();
        var raw = "Server=localhost;Database=orders;Min Pool Size=3;Command Timeout=75";

        var shaped = SqlServerPersistence.ApplyPoolOptions(raw, pool, "Orders");
        var builder = new SqlConnectionStringBuilder(shaped);

        builder.MinPoolSize.ShouldBe(3);
        builder.CommandTimeout.ShouldBe(75);
    }

    [Test]
    public void ApplyPoolOptions_truncates_application_name_to_128_chars()
    {
        var pool = new DatabasePoolOptions().Resolve();
        var longName = new string('b', 160);

        var shaped = SqlServerPersistence.ApplyPoolOptions("Server=localhost;Database=orders", pool, longName);
        var builder = new SqlConnectionStringBuilder(shaped);

        builder.ApplicationName.Length.ShouldBe(SqlServerPersistence.MaxApplicationNameLength);
    }

    [Test]
    public void IsPoolExhaustedOrTimeout_classifies_pool_exhaustion_invalid_operation()
    {
        var classifier = new SqlServerErrorClassifier();
        var poolEx = new InvalidOperationException(
            "Timeout expired.  The timeout period elapsed prior to obtaining a connection from the pool.  This may have occurred because all pooled connections were in use and max pool size was reached.");

        classifier.ProviderName.ShouldBe(SqlServerPersistence.ProviderName);
        classifier.IsPoolExhaustedOrTimeout(poolEx).ShouldBeTrue();
        classifier.IsPoolExhaustedOrTimeout(new InvalidOperationException("outer", poolEx)).ShouldBeTrue();
        classifier.IsPoolExhaustedOrTimeout(new InvalidOperationException("unrelated error")).ShouldBeFalse();
    }

    [TestCase(-2, false, true)]
    [TestCase(10928, true, false)]
    [TestCase(10929, true, false)]
    [TestCase(40197, true, false)]
    [TestCase(40501, true, false)]
    [TestCase(40613, true, false)]
    [TestCase(17142, true, false)]
    [TestCase(2627, false, false)]
    public void Error_numbers_distinguish_pool_limits_from_command_timeouts(
        int number, bool expectedPoolOrLimit, bool expectedTimeout)
    {
        SqlServerErrors.IsPoolOrLimitErrorNumber(number).ShouldBe(expectedPoolOrLimit);
        SqlServerErrors.IsTimeoutErrorNumber(number).ShouldBe(expectedTimeout);
    }

    [Test]
    public void IsPoolExhaustedOrTimeout_classifies_localized_pool_exhaustion_message()
    {
        var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            var rm = new System.Resources.ResourceManager(
                "Microsoft.Data.SqlClient.Resources.Strings",
                typeof(SqlConnection).Assembly);
            var localizedMessage = rm.GetString("ADP_PooledOpenTimeout", System.Globalization.CultureInfo.CurrentUICulture)!;

            var classifier = new SqlServerErrorClassifier();
            classifier.IsPoolExhaustedOrTimeout(new InvalidOperationException(localizedMessage)).ShouldBeTrue();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
