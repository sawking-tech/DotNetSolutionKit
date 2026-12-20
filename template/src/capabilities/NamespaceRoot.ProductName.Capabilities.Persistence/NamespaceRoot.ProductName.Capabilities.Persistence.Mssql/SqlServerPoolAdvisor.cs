using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;

/// <summary>
/// Fail-open SQL Server implementation of <see cref="IDatabasePoolAdvisor"/> that inspects
/// server connection limits, sibling service schemas, and active program names.
/// </summary>
public sealed class SqlServerPoolAdvisor(
    string connectionString,
    ILogger<SqlServerPoolAdvisor>? logger = null) : IDatabasePoolAdvisor
{
    /// <inheritdoc />
    public async Task<DatabasePoolAssessment> AssessAsync(
        ResolvedDatabasePoolOptions pool,
        string serviceName,
        CancellationToken cancellationToken = default)
    {
        int? serverMaxConnections = null;
        int? detectedServices = null;
        int? activeApplicationNames = null;

        try
        {
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            var configuredMax = await TryQueryIntAsync(
                conn,
                "SELECT CAST(value_in_use AS INT) FROM sys.configurations WHERE name = 'user connections';",
                "sys.configurations.user connections",
                cancellationToken);
            serverMaxConnections = configuredMax is > 0
                ? configuredMax
                : await TryQueryIntAsync(conn, "SELECT @@MAX_CONNECTIONS;", "@@MAX_CONNECTIONS", cancellationToken);

            detectedServices = await TryQueryIntAsync(
                conn,
                @"SELECT COUNT(DISTINCT s.name)
                  FROM sys.tables t
                  INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
                  WHERE t.name = '_service_metadata'
                    AND s.name NOT LIKE '%[_]hangfire';",
                "sys.tables._service_metadata",
                cancellationToken);

            activeApplicationNames = await TryQueryIntAsync(
                conn,
                @"SELECT COUNT(DISTINCT program_name)
                  FROM sys.dm_exec_sessions
                  WHERE is_user_process = 1
                    AND database_id = DB_ID()
                    AND program_name <> '';",
                "sys.dm_exec_sessions",
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Skipping SQL Server pool metadata check for service {ServiceName}", serviceName);
        }

        var warnings = DatabasePoolBudgetEvaluator.Evaluate(
            pool, serverMaxConnections, roleConnectionLimit: null, detectedServices);

        return new DatabasePoolAssessment(
            Topology: pool.Topology,
            EffectiveMaxPoolSize: pool.MaxPoolSize,
            ServerMaxConnections: serverMaxConnections,
            RoleConnectionLimit: null,
            DetectedServices: detectedServices,
            ActiveApplicationNames: activeApplicationNames,
            Warnings: warnings);
    }

    private async Task<int?> TryQueryIntAsync(
        SqlConnection conn,
        string sql,
        string label,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var cmd = new SqlCommand(sql, conn);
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
            logger?.LogDebug(ex, "Could not query SQL Server pool metadata ({Label})", label);
            return null;
        }
    }
}
