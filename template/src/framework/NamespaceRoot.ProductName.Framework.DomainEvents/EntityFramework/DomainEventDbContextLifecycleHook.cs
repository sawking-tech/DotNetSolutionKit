using Microsoft.EntityFrameworkCore;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

namespace NamespaceRoot.ProductName.Framework.DomainEvents;

/// <summary>
/// Connects <see cref="DbContextBase"/> transaction and discard notifications to the domain event pipeline.
/// </summary>
internal sealed class DomainEventDbContextLifecycleHook : IDbContextLifecycleHook
{
    public Task OnTransactionCommittedAsync(
        DbContext context, bool isRelational, CancellationToken cancellationToken = default)
        => !isRelational
            ? DomainEventCompletion.CommittedAsync(context, cancellationToken)
            : Task.CompletedTask;

    public Task OnTransactionRolledBackAsync(
        DbContext context, bool isRelational, CancellationToken cancellationToken = default)
        => !isRelational
            ? DomainEventCompletion.RolledBackAsync(context, cancellationToken)
            : Task.CompletedTask;

    public Task OnSaveFailedAsync(
        DbContext context, bool isRelational, Exception exception, CancellationToken cancellationToken = default)
        => !isRelational
            ? DomainEventCompletion.HandleSaveFailureAsync(context, exception, cancellationToken)
            : Task.CompletedTask;

    public void OnChangesDiscarded(DbContext context)
    {
        if (DomainEventInfrastructureResolver.TryResolve(context, out var storage, out _) && !storage.IsDispatching)
            storage.Clear();
    }
}
