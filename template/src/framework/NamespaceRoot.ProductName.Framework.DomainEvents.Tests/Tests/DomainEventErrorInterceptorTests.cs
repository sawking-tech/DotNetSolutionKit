using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework.Events;

namespace NamespaceRoot.ProductName.Framework.DomainEvents.Tests.Tests;

/// <summary>
/// Unit tests for <see cref="DomainEventErrorInterceptor"/>: captures command exceptions into
/// <see cref="IDomainEventStorage.LastException"/> only when a context and active transaction exist.
/// </summary>
[TestFixture]
[TestOf(typeof(DomainEventErrorInterceptor))]
[Parallelizable(ParallelScope.All)]
public class DomainEventErrorInterceptorTests
{
    [TestCase(false, false, false, false, TestName = "CommandFailed skips when context is null")]
    [TestCase(true, false, false, false, TestName = "CommandFailedAsync skips when context is null")]
    [TestCase(false, true, false, false, TestName = "CommandFailed skips when no transaction is active")]
    [TestCase(true, true, false, false, TestName = "CommandFailedAsync skips when no transaction is active")]
    [TestCase(false, true, true, true, TestName = "CommandFailed captures LastException when transaction is active")]
    [TestCase(true, true, true, true, TestName = "CommandFailedAsync captures LastException when transaction is active")]
    public async Task CommandFailed_CapturesExceptionOnlyWithContextAndActiveTransaction(
        bool asyncCall, bool hasContext, bool hasTransaction, bool expectsCaptured)
    {
        var interceptor = new DomainEventErrorInterceptor();
        var failure = new InvalidOperationException("command boom");
        var services = new ServiceCollection();
        services.AddDomainEventCore();
        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IDomainEventStorage>();

        var tx = new StubTransaction();
        await using var internalServices = new ServiceCollection()
            .AddEntityFrameworkInMemoryDatabase()
            .Replace(ServiceDescriptor.Scoped<IDbContextTransactionManager>(_ => new StubTransactionManager(tx)))
            .BuildServiceProvider();

        var options = new DbContextOptionsBuilder<ErrorTestDbContext>()
            .UseInMemoryDatabase($"err-int-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(internalServices)
            .UseApplicationServiceProvider(scope.ServiceProvider)
            .Options;
        await using var db = new ErrorTestDbContext(options);

        if (hasTransaction)
            await db.Database.BeginTransactionAsync();

        var eventData = new CommandErrorEventData(
            eventDefinition: null!,
            messageGenerator: null!,
            connection: null!,
            command: null!,
            logCommandText: string.Empty,
            context: hasContext ? db : null,
            executeMethod: DbCommandMethod.ExecuteNonQuery,
            commandId: Guid.NewGuid(),
            connectionId: Guid.NewGuid(),
            exception: failure,
            async: asyncCall,
            logParameterValues: false,
            startTime: DateTimeOffset.UtcNow,
            duration: TimeSpan.Zero,
            commandSource: CommandSource.SaveChanges);

        using (DomainEventScopeContext.Use(scope.ServiceProvider))
        {
            if (asyncCall)
                await interceptor.CommandFailedAsync(null!, eventData, CancellationToken.None);
            else
                interceptor.CommandFailed(null!, eventData);
        }

        if (expectsCaptured)
            storage.LastException.ShouldBeSameAs(failure);
        else
            storage.LastException.ShouldBeNull();
    }

    private sealed class ErrorTestDbContext(DbContextOptions<ErrorTestDbContext> options) : DbContext(options);

    private sealed class StubTransactionManager(IDbContextTransaction transaction) : IDbContextTransactionManager
    {
        public IDbContextTransaction? CurrentTransaction { get; private set; }

        public IDbContextTransaction BeginTransaction() => CurrentTransaction = transaction;

        public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentTransaction = transaction);

        public void CommitTransaction() { }
        public Task CommitTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RollbackTransaction() { }
        public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ResetState() => CurrentTransaction = null;
        public Task ResetStateAsync(CancellationToken cancellationToken = default)
        {
            CurrentTransaction = null;
            return Task.CompletedTask;
        }
    }

    private sealed class StubTransaction : IDbContextTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public void Commit() { }
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Rollback() { }
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
