using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
//#if (Database != "mssql")
using NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;
//#endif
//#if (Database == "mssql")
using NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;
//#endif

namespace NamespaceRoot.ProductName.Framework.Testing;

/// <summary>
/// The provider of the solution's database, for a context a unit test builds without connecting to it:
/// the model and the SQL it would send are the provider's own.
/// </summary>
public static class TestDatabase
{
    public static DbContextOptionsBuilder<TContext> UseSolutionDatabase<TContext>(
        this DbContextOptionsBuilder<TContext> builder, string connectionString)
        where TContext : DbContext
    {
//#if (Database != "mssql")
        builder.UsePostgresDatabase(connectionString);
//#endif
//#if (Database == "mssql")
        builder.UseSqlServerDatabase(connectionString);
//#endif
        return builder;
    }

    /// <summary>
    /// Registers the solution database provider's persistence services (error classifier, migration lock,
    /// outbox dialect, case-insensitive search and short-id generator) for <typeparamref name="TContext"/>.
    /// </summary>
    public static IServiceCollection AddSolutionDatabasePersistence<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
//#if (Database != "mssql")
        return services.AddPostgresPersistence<TContext>();
//#endif
//#if (Database == "mssql")
        return services.AddSqlServerPersistence<TContext>();
//#endif
    }
}
