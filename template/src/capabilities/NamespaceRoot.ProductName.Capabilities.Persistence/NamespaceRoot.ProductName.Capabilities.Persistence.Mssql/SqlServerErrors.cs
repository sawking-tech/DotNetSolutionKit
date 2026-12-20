using System.Globalization;
using System.Resources;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;

/// <summary>What a SQL Server error means to the platform.</summary>
public static class SqlServerErrors
{
    private const string PooledOpenTimeoutResourceKey = "ADP_PooledOpenTimeout";

    // 2627: a PRIMARY KEY or UNIQUE constraint; 2601: a unique index.
    private static readonly int[] UniqueViolationNumbers = [2627, 2601];

    // 10928/10929: resource limits; 40197/40501/40613: transient service/availability;
    // 17142: SQL Server paused. (-2 is intentionally excluded here because SqlClient also
    // raises -2 for command/query timeouts; connection-open timeouts go through IsConnectionTimeout.)
    private static readonly HashSet<int> PoolOrLimitNumbers =
    [
        10928, 10929, 40197, 40501, 40613, 17142
    ];

    private const int TimeoutErrorNumber = -2;

    private static readonly ResourceManager SqlClientStrings = new(
        "Microsoft.Data.SqlClient.Resources.Strings",
        typeof(SqlConnection).Assembly);

    /// <summary>An insert or update refused by a unique index or constraint.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql && UniqueViolationNumbers.Contains(sql.Number);

    /// <summary>True when a SQL Server error number represents pool/resource throttling (excludes -2 command timeouts).</summary>
    internal static bool IsPoolOrLimitErrorNumber(int number) => PoolOrLimitNumbers.Contains(number);

    /// <summary>True when a SQL Server error number represents a timeout (-2).</summary>
    internal static bool IsTimeoutErrorNumber(int number) => number == TimeoutErrorNumber;

    /// <summary>
    /// True when <paramref name="exception"/> or any inner exception represents SQL Server connection
    /// pool exhaustion or resource/availability throttling. Excludes command/query timeouts (-2).
    /// Matches SqlClient's localized <c>ADP_PooledOpenTimeout</c> resource so classification works on
    /// non-English runtimes as well as English ones.
    /// </summary>
    public static bool IsPoolExhaustedOrTimeout(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql && IsPoolOrLimitErrorNumber(sql.Number))
                return true;

            if (current is InvalidOperationException ioe && IsPooledOpenTimeout(ioe))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when a connection-open failure is a SQL Server timeout (error -2 or <see cref="TimeoutException"/>).
    /// Only call from connection-open interception paths, never from arbitrary command exception handlers.
    /// </summary>
    public static bool IsConnectionTimeout(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql && IsTimeoutErrorNumber(sql.Number))
                return true;

            if (current is TimeoutException)
                return true;
        }

        return false;
    }

    private static bool IsPooledOpenTimeout(InvalidOperationException exception)
    {
        var message = exception.Message;
        if (message.Contains("Timeout expired", StringComparison.OrdinalIgnoreCase)
            && message.Contains("pool", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var localized = SqlClientStrings.GetString(PooledOpenTimeoutResourceKey, CultureInfo.CurrentUICulture);
            return !string.IsNullOrEmpty(localized) && string.Equals(message, localized, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is MissingManifestResourceException or MissingSatelliteAssemblyException or InvalidOperationException)
        {
            return false;
        }
    }
}
