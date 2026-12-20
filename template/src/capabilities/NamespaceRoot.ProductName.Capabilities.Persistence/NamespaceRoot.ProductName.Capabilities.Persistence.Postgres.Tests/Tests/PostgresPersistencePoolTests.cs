using Npgsql;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres.Tests.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class PostgresPersistencePoolTests
{
    [Test]
    public void ApplyPoolOptions_applies_resolved_defaults_and_application_name()
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared }.Resolve();

        var shaped = PostgresPersistence.ApplyPoolOptions(
            "Host=localhost;Database=orders",
            pool,
            "My.Orders.Service");

        var builder = new NpgsqlConnectionStringBuilder(shaped);
        builder.MaxPoolSize.ShouldBe(20);
        builder.MinPoolSize.ShouldBe(0);
        builder.Timeout.ShouldBe(5);
        builder.CommandTimeout.ShouldBe(30);
        builder.ConnectionIdleLifetime.ShouldBe(60);
        builder.ApplicationName.ShouldBe("My.Orders.Service");
    }

    [TestCase("Maximum Pool Size=42", 42)]
    [TestCase("MaxPoolSize=37", 37)]
    public void ApplyPoolOptions_preserves_explicit_max_pool_size_aliases(string fragment, int expected)
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared }.Resolve();
        var shaped = PostgresPersistence.ApplyPoolOptions($"Host=localhost;Database=orders;{fragment}", pool, "Orders");

        new NpgsqlConnectionStringBuilder(shaped).MaxPoolSize.ShouldBe(expected);
    }

    [TestCase("Minimum Pool Size=7", 7)]
    [TestCase("MinPoolSize=4", 4)]
    public void ApplyPoolOptions_preserves_explicit_min_pool_size_aliases(string fragment, int expected)
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared }.Resolve();
        var shaped = PostgresPersistence.ApplyPoolOptions($"Host=localhost;Database=orders;{fragment}", pool, "Orders");

        new NpgsqlConnectionStringBuilder(shaped).MinPoolSize.ShouldBe(expected);
    }

    [Test]
    public void ApplyPoolOptions_preserves_explicit_timeouts_idle_lifetime_and_application_name()
    {
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Dedicated }.Resolve();
        var raw = "Host=localhost;Database=orders;Timeout=12;Command Timeout=90;Connection Idle Lifetime=120;Application Name=custom-app";

        var shaped = PostgresPersistence.ApplyPoolOptions(raw, pool, "Orders");
        var builder = new NpgsqlConnectionStringBuilder(shaped);

        builder.Timeout.ShouldBe(12);
        builder.CommandTimeout.ShouldBe(90);
        builder.ConnectionIdleLifetime.ShouldBe(120);
        builder.ApplicationName.ShouldBe("custom-app");
    }

    [Test]
    public void ApplyPoolOptions_truncates_application_name_to_63_chars()
    {
        var pool = new DatabasePoolOptions().Resolve();
        var longName = new string('a', 90);

        var shaped = PostgresPersistence.ApplyPoolOptions("Host=localhost;Database=orders", pool, longName);
        var builder = new NpgsqlConnectionStringBuilder(shaped);

        builder.ApplicationName!.Length.ShouldBe(PostgresPersistence.MaxApplicationNameLength);
    }

    [TestCase("53300", true)]
    [TestCase("53400", true)]
    [TestCase("57P03", true)]
    [TestCase("23505", false)]
    [TestCase("42P01", false)]
    public void IsPoolExhaustedOrTimeout_classifies_sqlstates(string sqlState, bool expected)
    {
        var ex = new PostgresException("err", "ERROR", "ERROR", sqlState);
        var wrapped = new InvalidOperationException("outer", ex);
        var classifier = new PostgresErrorClassifier();

        classifier.IsPoolExhaustedOrTimeout(ex).ShouldBe(expected);
        classifier.IsPoolExhaustedOrTimeout(wrapped).ShouldBe(expected);
    }

    [Test]
    public void IsPoolExhaustedOrTimeout_classifies_npgsql_pool_messages_and_excludes_command_read_timeouts()
    {
        var classifier = new PostgresErrorClassifier();

        classifier.ProviderName.ShouldBe(PostgresPersistence.ProviderName);
        classifier.IsPoolExhaustedOrTimeout(new NpgsqlException(
            "The connection pool has been exhausted, either raise 'Max Pool Size' (currently 1) or 'Timeout' (currently 1 seconds)."))
            .ShouldBeTrue();
        classifier.IsPoolExhaustedOrTimeout(new NpgsqlException("FATAL: 53300: sorry, too many clients already")).ShouldBeTrue();
        classifier.IsPoolExhaustedOrTimeout(new TimeoutException("Timeout while attempting to connect")).ShouldBeTrue();

        // Command read timeouts MUST NOT be misclassified as pool exhaustion (would turn slow queries into 503).
        var commandTimeout = new NpgsqlException("Exception while reading from stream", new TimeoutException("Timeout during reading attempt"));
        classifier.IsPoolExhaustedOrTimeout(commandTimeout).ShouldBeFalse();
        classifier.IsConnectionTimeout(commandTimeout).ShouldBeTrue();

        classifier.IsPoolExhaustedOrTimeout(new InvalidOperationException("unrelated failure")).ShouldBeFalse();
    }
}
