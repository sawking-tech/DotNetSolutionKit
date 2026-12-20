using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NamespaceRoot.ProductName.Common.Contracts.Diagnostics;
using NamespaceRoot.ProductName.Framework.Testing;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests.Integration;

/// <summary>
/// Exercises <see cref="OutboxStatsQuery.RunAsync"/> and the live
/// <c>GET /api/v1/diagnostics/outbox-stats</c> endpoint against a real MassTransit outbox table
/// created from <c>AddTransactionalOutbox</c>.
/// </summary>
internal abstract class OutboxDiagnosticsTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly DateTime SeededOldestPendingAt = new(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SeededLastSentAt = new(2026, 10, 1, 9, 5, 0, DateTimeKind.Utc);

    private string? _database;
    private string _connection = null!;

    protected sealed class OutboxDb(DbContextOptions<OutboxDb> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.AddTransactionalOutbox("orders");
    }

    [SetUp]
    public async Task CreateDatabase()
    {
        var name = $"outbox_diag_{Guid.NewGuid():N}";
        _connection = await CreateDatabaseAsync(name);
        _database = name;

        var options = new DbContextOptionsBuilder<OutboxDb>()
            .UseSolutionDatabase(_connection)
            .Options;
        await using var db = new OutboxDb(options);
        await db.Database.EnsureCreatedAsync();

        db.Set<OutboxMessage>().AddRange(
            new OutboxMessage
            {
                MessageId = Guid.NewGuid(),
                EnqueueTime = SeededOldestPendingAt,
                SentTime = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
                ContentType = "application/vnd.masstransit+json",
                MessageType = "urn:message:Orders:OrderCreated",
                Body = """{"message":{"orderId":"order-live-1"}}""",
            },
            new OutboxMessage
            {
                MessageId = Guid.NewGuid(),
                EnqueueTime = new DateTime(2026, 10, 1, 9, 0, 0, DateTimeKind.Utc),
                SentTime = SeededLastSentAt,
                ContentType = "application/vnd.masstransit+json",
                MessageType = "urn:message:Orders:OrderCreated",
                Body = """{"message":{"orderId":"order-sent-2"}}""",
            });
        await db.SaveChangesAsync();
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

    [Test(Description = "GET /api/v1/diagnostics/outbox-stats resolves the provider dialect from DI and returns real pending, sent, and filtered sample rows")]
    public async Task Should_ReturnLiveOutboxStats_When_EndpointCalledAgainstRealDatabase()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddSolutionDatabasePersistence<OutboxDb>();
        builder.Services.AddDbContext<OutboxDb>(opts => ConfigureDatabase(opts, _connection));

        await using var app = builder.Build();
        app.MapOutboxDiagnostics<OutboxDb>();
        await app.StartAsync();

        using var client = app.GetTestClient();

        var unfilteredResponse = await client.GetAsync("/api/v1/diagnostics/outbox-stats");
        unfilteredResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var unfiltered = await unfilteredResponse.Content.ReadFromJsonAsync<OutboxStatsResponse>(WebJson);
        unfiltered.ShouldNotBeNull();
        unfiltered.Pending.ShouldBe(1);
        unfiltered.Sent.ShouldBe(1);
        unfiltered.OldestPendingAt.ShouldBe(SeededOldestPendingAt);
        unfiltered.LastSentAt.ShouldBe(SeededLastSentAt);
        unfiltered.Sample.Count.ShouldBe(2);

        var filteredResponse = await client.GetAsync("/api/v1/diagnostics/outbox-stats?filter=order-live-1&sampleSize=5");
        filteredResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var filtered = await filteredResponse.Content.ReadFromJsonAsync<OutboxStatsResponse>(WebJson);
        filtered.ShouldNotBeNull();
        filtered.Pending.ShouldBe(1);
        filtered.Sent.ShouldBe(1);
        filtered.Sample.ShouldHaveSingleItem().SentTime.ShouldBeNull();
    }
}
