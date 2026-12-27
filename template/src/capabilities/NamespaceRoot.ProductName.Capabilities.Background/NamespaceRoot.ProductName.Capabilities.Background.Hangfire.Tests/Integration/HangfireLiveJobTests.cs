using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NamespaceRoot.ProductName.Common.Domain;
using NamespaceRoot.ProductName.Common.Domain.Context;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;
using NamespaceRoot.ProductName.Common.Infrastructure.Security;
using NamespaceRoot.ProductName.Framework.DomainEvents;
using NamespaceRoot.ProductName.Framework.DomainEvents.Handlers;
using NamespaceRoot.ProductName.Framework.Testing;
using NamespaceRoot.ProductName.Framework.Testing.Stubs;

namespace NamespaceRoot.ProductName.Capabilities.Background.Hangfire.Tests.Integration;

/// <summary>
/// Live Hangfire server integration tests against a real database (PostgreSQL or SQL Server),
/// proving that <see cref="DomainEventJobActivator"/> and <see cref="JobActorPropagationFilter"/>
/// preserve ambient domain-event scope and enqueuing actor identity on a real worker thread.
/// </summary>
[NonParallelizable]
internal abstract class HangfireLiveJobTests
{
    private const string SchemaName = "hangfire_live";
    private static readonly TimeSpan JobTimeout = TimeSpan.FromSeconds(20);

    private string? _database;
    private string _connection = null!;

    public sealed record JobItemCreated(IDomainExecutionContext Context, Guid Id, string Code) : IDomainEvent
    {
        public DateTimeOffset OccurredAt { get; init; } = Context.TimeProvider.GetUtcNow();
    }

    public sealed class JobItem : AggregateRoot<Guid>
    {
        private JobItem() { }

        public JobItem(IDomainExecutionContext context, string code)
        {
            Id = Guid.NewGuid();
            Code = code;
            AddDomainEvent(new JobItemCreated(context, Id, code));
        }

        public string Code { get; private set; } = string.Empty;
    }

    public sealed class HangfireLiveDb(DbContextOptions<HangfireLiveDb> options) : DbContextBase(options)
    {
        public DbSet<JobItem> Items => Set<JobItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<JobItem>(entity =>
            {
                entity.ToTable("hangfire_live_items", "orders");
                entity.Ignore(e => e.DomainEvents);
                entity.Property(e => e.Code).HasMaxLength(120);
            });
        }
    }

    internal sealed record CapturedJobExecution(
        bool HasAmbientScope,
        Guid ActorUserId,
        string? ActorLogin,
        Guid? ActorTenantId);

    internal sealed class Probe
    {
        public List<string> Phases { get; } = [];
        public TaskCompletionSource<CapturedJobExecution> Executed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> PostCommitCompleted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal sealed class JobItemCreatedPreSaveHandler(Probe probe) : IDomainPreSaveHandler<JobItemCreated>
    {
        public Task Handle(JobItemCreated e, CancellationToken ct, object? data = null)
        {
            lock (probe.Phases)
                probe.Phases.Add("pre-save");
            return Task.CompletedTask;
        }
    }

    internal sealed class JobItemCreatedPostCommitHandler(Probe probe) : IDomainPostCommitHandler<JobItemCreated>
    {
        public Task Handle(JobItemCreated e, CancellationToken ct, object? data = null)
        {
            lock (probe.Phases)
                probe.Phases.Add("post-commit");
            probe.PostCommitCompleted.TrySetResult(true);
            return Task.CompletedTask;
        }
    }

    public sealed class LiveJob(
        HangfireLiveDb db,
        IDomainExecutionContext execution,
        IUserContext userContext,
        Probe probe)
    {
        public async Task ExecuteAsync(string code)
        {
            var hasAmbientScope = DomainEventScopeContext.Current is not null;
            var actorUserId = userContext.UserId;
            var actorLogin = userContext.Login;
            var actorTenantId = userContext.TenantId;

            await db.BeginTransactionAsync();
            db.Items.Add(new JobItem(execution, code));
            await db.CommitTransactionAsync();

            probe.Executed.TrySetResult(new CapturedJobExecution(
                hasAmbientScope,
                actorUserId,
                actorLogin,
                actorTenantId));
        }
    }

    [SetUp]
    public async Task CreateDatabase()
    {
        var name = $"hangfire_live_{Guid.NewGuid():N}";
        _connection = await CreateDatabaseAsync(name);
        _database = name;

        var options = new DbContextOptionsBuilder<HangfireLiveDb>()
            .UseSolutionDatabase(_connection)
            .Options;
        await using var db = new HangfireLiveDb(options);
        await db.Database.EnsureCreatedAsync();
    }

    [TearDown]
    public async Task DropDatabase()
    {
        if (_database is not null)
            await DropDatabaseAsync(_database);
    }

    protected abstract Task<string> CreateDatabaseAsync(string name);

    protected abstract Task DropDatabaseAsync(string name);

    protected abstract void ConfigureDatabase(DbContextOptionsBuilder options, string connection);

    [Test(Description = "A real Hangfire worker executes an enqueued job through DomainEventJobActivator and JobActorPropagationFilter, persisting to the database and firing PreSave and PostCommit with the enqueuing actor")]
    public async Task Should_ExecuteBackgroundJob_WithRestoredActorAndDomainEventPhases()
    {
        var probe = new Probe();
        var actorId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var actor = new UserContextMock(actorId.ToString(), login: "job-actor@example.com") { TenantId = tenantId };

        using var host = Host.CreateDefaultBuilder()
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .ConfigureServices(services =>
            {
                services.AddSingleton(TimeProvider.System);
                services.AddExecutionContext();
                services.AddSingleton(probe);
                services.AddDomainEventCore();
                services.AddDomainEventPersistence();
                services.AddScoped<IDomainPreSaveHandler<JobItemCreated>, JobItemCreatedPreSaveHandler>();
                services.AddScoped<IDomainPostCommitHandler<JobItemCreated>, JobItemCreatedPostCommitHandler>();
                services.AddSolutionDatabasePersistence<HangfireLiveDb>();
                services.AddDbContext<HangfireLiveDb>((sp, options) =>
                {
                    ConfigureDatabase(options, _connection);
                    options.ApplyDomainEventInterceptors(sp);
                });
                services.AddSingleton<IHangfireSettings>(new HangfireSettings
                {
                    DashboardUser = "admin",
                    DashboardPassword = "test-password-1234",
                    WorkerCount = 2,
                });
                services.AddHangfireJobs(_connection, "orders", SchemaName);
            })
            .Build();

        var filter = host.Services.GetRequiredService<JobActorPropagationFilter>();
        try
        {
            await host.StartAsync();
            const string code = "job-order-99";
            using (JobActorContext.Use(actor))
            {
                var client = host.Services.GetRequiredService<IBackgroundJobClient>();
                client.Enqueue<LiveJob>(job => job.ExecuteAsync(code));
            }

            var captured = await probe.Executed.Task.WaitAsync(JobTimeout);
            await probe.PostCommitCompleted.Task.WaitAsync(JobTimeout);

            captured.HasAmbientScope.ShouldBeTrue();
            captured.ActorUserId.ShouldBe(actorId);
            captured.ActorLogin.ShouldBe("job-actor@example.com");
            captured.ActorTenantId.ShouldBe(tenantId);

            lock (probe.Phases)
                probe.Phases.ShouldBe(["pre-save", "post-commit"]);

            await using var verifyScope = host.Services.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HangfireLiveDb>();
            var codes = await verifyDb.Items.Select(i => i.Code).ToListAsync();
            codes.ShouldBe([code]);
        }
        finally
        {
            try
            {
                await host.StopAsync();
            }
            finally
            {
                GlobalJobFilters.Filters.Remove(filter);
            }
        }
    }

    [Test]
    public void EnsureSchemaInstalled_is_idempotent_and_allows_startup_without_ddl()
    {
        const string isolatedSchema = "hangfire_preinstall";

        HangfireSchemaInitializer.EnsureSchemaInstalled(_connection, "orders", isolatedSchema);
        HangfireSchemaInitializer.EnsureSchemaInstalled(_connection, "orders", isolatedSchema);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHangfireSettings>(new HangfireSettings
        {
            DashboardUser = "admin",
            DashboardPassword = "test-password-1234",
            WorkerCount = 1,
        });

        // Must pass read-only schema guard with zero DDL after EnsureSchemaInstalled.
        Should.NotThrow(() =>
            services.AddHangfireJobs(
                _connection,
                "orders",
                isolatedSchema,
                applyMigrationsOnStartup: false));

        // Foreign service name must still fail loudly in read-only mode.
        var foreignServices = new ServiceCollection();
        foreignServices.AddLogging();
        foreignServices.AddSingleton<IHangfireSettings>(new HangfireSettings
        {
            DashboardUser = "admin",
            DashboardPassword = "test-password-1234",
            WorkerCount = 1,
        });

        Should.Throw<InvalidOperationException>(() =>
            foreignServices.AddHangfireJobs(
                _connection,
                "billing",
                isolatedSchema,
                applyMigrationsOnStartup: false))
            .Message.ShouldContain("already owned by 'orders'");
    }
}
