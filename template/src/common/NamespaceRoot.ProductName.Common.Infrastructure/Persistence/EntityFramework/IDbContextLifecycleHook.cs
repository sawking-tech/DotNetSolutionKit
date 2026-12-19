using Microsoft.EntityFrameworkCore;

namespace NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Neutral lifecycle notification point invoked by <see cref="DbContextBase"/> so modules can react
/// to transaction completion, save failures, and change discard without coupling the kernel to any module.
/// </summary>
/// <remarks>
/// Implementations MUST be registered as <b>Singletons</b> because they are resolved from
/// <c>CoreOptionsExtension.ApplicationServiceProvider</c> (matching <c>DbContextPool</c> and
/// <c>DomainEventPreSaveInterceptor</c>). Resolve scoped services via an ambient context or accessor
/// inside each hook method.
/// </remarks>
public interface IDbContextLifecycleHook
{
    /// <summary>
    /// Called after <see cref="DbContextBase.CommitTransactionAsync"/> commits and disposes the transaction.
    /// </summary>
    Task OnTransactionCommittedAsync(DbContext context, bool isRelational, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// Called after <see cref="DbContextBase.RollbackTransactionAsync"/> rolls back and disposes the transaction.
    /// </summary>
    Task OnTransactionRolledBackAsync(DbContext context, bool isRelational, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// Called when <see cref="DbContextBase.SaveChangesAsync"/> catches a persistence failure
    /// (such as <see cref="DbUpdateConcurrencyException"/> or a unique violation) before wrapping it,
    /// or when <see cref="DbContextBase.CommitTransactionAsync"/> catches a failure before rolling back.
    /// Providers like InMemory can throw these directly without invoking EF's failure interceptors.
    /// </summary>
    Task OnSaveFailedAsync(DbContext context, bool isRelational, Exception exception, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// Called after <see cref="DbContextBase.DiscardChanges"/> resets tracked entries.
    /// </summary>
    void OnChangesDiscarded(DbContext context) { }
}
