using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;

/// <summary>What a PostgreSQL error means to the platform.</summary>
public static class PostgresErrors
{
    private static readonly HashSet<string> PoolOrLimitSqlStates = new(StringComparer.Ordinal)
    {
        PostgresErrorCodes.TooManyConnections,   // 53300
        PostgresErrorCodes.ConfigurationLimitExceeded, // 53400
        PostgresErrorCodes.CannotConnectNow,     // 57P03
    };

    /// <summary>An insert or update refused by a unique index or constraint (SQLSTATE 23505).</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>
    /// True when <paramref name="exception"/> or any inner exception represents PostgreSQL connection
    /// pool exhaustion, server connection-limit rejection (SQLSTATE 53300, 53400, 57P03), or a
    /// connection-open timeout. Excludes command/query read timeouts.
    /// </summary>
    public static bool IsPoolExhaustedOrTimeout(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException pg && PoolOrLimitSqlStates.Contains(pg.SqlState))
                return true;

            if (current is NpgsqlException npgsql)
            {
                if (npgsql.Message.Contains("connection pool has been exhausted", StringComparison.OrdinalIgnoreCase)
                    || npgsql.Message.Contains("too many clients", StringComparison.OrdinalIgnoreCase)
                    || npgsql.Message.Contains("attempting to connect", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (current is TimeoutException timeout && IsConnectionOpenTimeout(timeout))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when a connection-open failure contains a timeout. Only call from connection-open
    /// interception paths, never from arbitrary request/command exception handlers.
    /// </summary>
    public static bool IsConnectionTimeout(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException)
                return true;
        }

        return false;
    }

    private static bool IsConnectionOpenTimeout(TimeoutException timeout) =>
        timeout.Message.Contains("connection pool", StringComparison.OrdinalIgnoreCase)
        || timeout.Message.Contains("attempting to connect", StringComparison.OrdinalIgnoreCase);
}
