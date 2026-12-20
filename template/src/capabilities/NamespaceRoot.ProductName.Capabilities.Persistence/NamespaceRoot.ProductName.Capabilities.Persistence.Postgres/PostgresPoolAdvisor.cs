using Microsoft.Extensions.Logging;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;

/// <summary>
/// Fail-open PostgreSQL implementation of <see cref="IDatabasePoolAdvisor"/> that inspects
/// server connection limits, role limits, sibling service schemas, and active application names.
/// </summary>
public sealed class PostgresPoolAdvisor(
    string connectionString,
    ILogger<PostgresPoolAdvisor>? logger = null) : IDatabasePoolAdvisor
{
    /// <inheritdoc />
    public async Task<DatabasePoolAssessment> AssessAsync(
        ResolvedDatabasePoolOptions pool,
        string serviceName,
        CancellationToken cancellationToken = default)
    {
        int? serverMaxConnections = null;
        int? roleConnectionLimit = null;
        int? detectedServices = null;
        int? activeApplicationNames = null;

        try
        {
            await using var conn = new Npgsql.NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            serverMaxConnections = await TryQueryIntAsync(conn, "SHOW max_connections;", "SHOW max_connections", cancellationToken);
            roleConnectionLimit = await TryQueryIntAsync(
                conn,
                "SELECT rolconnlimit FROM pg_roles WHERE rolname = current_user;",
                "pg_roles.rolconnlimit",
                cancellationToken);
            detectedServices = await TryQueryIntAsync(
                conn,
                @"SELECT COUNT(DISTINCT table_schema)
                  FROM information_schema.tables
                  WHERE table_name = '_service_metadata'
                    AND table_schema NOT LIKE '%\_hangfire' ESCAPE '\';",
                "information_schema.tables",
                cancellationToken);
            activeApplicationNames = await TryQueryIntAsync(
                conn,
                @"SELECT COUNT(DISTINCT application_name)
                  FROM pg_stat_activity
                  WHERE datname = current_database()
                    AND application_name <> '';",
                "pg_stat_activity",
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Skipping PostgreSQL pool metadata check for service {ServiceName}", serviceName);
        }

        var warnings = DatabasePoolBudgetEvaluator.Evaluate(
            pool, serverMaxConnections, roleConnectionLimit, detectedServices);

        return new DatabasePoolAssessment(
            Topology: pool.Topology,
            EffectiveMaxPoolSize: pool.MaxPoolSize,
            ServerMaxConnections: serverMaxConnections,
            RoleConnectionLimit: roleConnectionLimit,
            DetectedServices: detectedServices,
            ActiveApplicationNames: activeApplicationNames,
            Warnings: warnings);
    }

    private async Task<int?> TryQueryIntAsync(
        Npgsql.NpgsqlConnection conn,
        string sql,
        string label,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
            var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
            return scalar switch
            {
                null or DBNull => null,
                int i => i,
                long l => checked((int)l),
                short s => s,
                string text when int.TryParse(text, out var parsed) => parsed,
                _ => null
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Could not query PostgreSQL pool metadata ({Label})", label);
            return null;
        }
    }
}
