using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NamespaceRoot.ProductName.Framework.DomainEvents;
using NamespaceRoot.ProductName.Framework.Testing;
using NamespaceRoot.ProductName.Framework.Testing.Integration;

namespace NamespaceRoot.ProductName.Common.Tests.Integration;

/// <summary>
/// Real-database <see cref="RealDbDomainEventPhasesTests"/> fixture running on SQL Server.
/// </summary>
[TestFixture]
[Category(TestCategories.Integration)]
internal sealed class SqlServerDomainEventPhasesTests : RealDbDomainEventPhasesTests
{
    private sealed class Context : SqlServerIntegrationTestBase<Writes, RealDbThingsDb>
    {
        private Context(string admin, string name, string connection, Action<IServiceCollection>? configure)
            : base(admin, name, connection, configure) { }

        public static async Task<Context> CreateAsync(Phases phases)
        {
            var context = await CreateCoreAsync<Context>(SqlServer.ConnectionString(), "common_events",
                (admin, name, connection, configure) => new Context(admin, name, connection, configure),
                services =>
                {
                    services.AddSingleton(phases);
                    services.AddLogging();
                    services.AddDomainEvents(typeof(BeforeSave), typeof(AfterCommit), typeof(OnRollback));
                });
            // The model has no migrations, and the database cloned from the migrated template already has the
            // history table, so EnsureCreated would see tables and create none.
            await context.ExecuteAsync<RealDbThingsDb>(db => db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync());
            return context;
        }
    }

    protected override async Task<ServiceDbTestExecutionContext<Writes, RealDbThingsDb>> CreateContextAsync(Phases phases) =>
        await Context.CreateAsync(phases);
}
