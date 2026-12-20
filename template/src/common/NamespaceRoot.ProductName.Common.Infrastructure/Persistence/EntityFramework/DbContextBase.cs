using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Common.Domain.Events;
using NamespaceRoot.ProductName.Common.Domain.Persistence;
using NamespaceRoot.ProductName.Common.Exceptions;

namespace NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

public abstract class DbContextBase : DbContext, IUnitOfWork
{
    private IDbContextTransaction? _currentTransaction;

    protected DbContextBase(DbContextOptions options)
        : base(options)
    {
    }

    private IServiceProvider? GetApplicationServiceProvider() =>
        (this as IInfrastructure<IServiceProvider>)?.Instance
            ?.GetService<IDbContextOptions>()
            ?.Extensions.OfType<CoreOptionsExtension>()
            .FirstOrDefault()
            ?.ApplicationServiceProvider;

    private IEnumerable<IDbContextLifecycleHook> GetLifecycleHooks() =>
        GetApplicationServiceProvider()?.GetServices<IDbContextLifecycleHook>()
        ?? [];

    #region IUnitOfWork Implementation

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new NotSupportedException(
            "Synchronous SaveChanges is not supported on DbContextBase; use SaveChangesAsync so domain events, audit, and error translation run.");

    // ReSharper disable once RedundantOverriddenMember
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // Notify hooks before wrapping so modules receive the failure even on providers (such
            // as InMemory) that throw without calling EF's save-failure or concurrency interceptors.
            await NotifySaveFailedAsync(exception, cancellationToken);

            // A row changed by someone else since it was read: the caller reloads and tries again,
            // which a 409 says. Left as it is, the EF exception reaches the client as a 500.
            throw new ConcurrencyException(ConcurrencyMessage, exception);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await NotifySaveFailedAsync(exception, cancellationToken);

            // A refused insert reaches the caller as the refusal it is, naming the field, instead
            // of whatever the database driver says at five hundred. The idempotency log leans on
            // this too: a replayed request collides on its key and is answered from the record.
            throw new UniqueViolationException(UniqueViolationMessage, exception);
        }
    }

    private async Task NotifySaveFailedAsync(Exception exception, CancellationToken cancellationToken)
    {
        var isRelational = Database.IsRelational();
        foreach (var hook in GetLifecycleHooks())
        {
            try
            {
                await hook.OnSaveFailedAsync(this, isRelational, exception, cancellationToken);
            }
            catch
            {
                // Preserve the primary persistence failure being wrapped and rethrown.
            }
        }
    }

    private const string UniqueViolationMessage = "A record with these values already exists.";

    private const string ConcurrencyMessage = "The row was changed by another write since it was read.";

    private bool IsUniqueViolation(DbUpdateException exception) =>
        GetApplicationServiceProvider()
            ?.GetServices<IDbErrorClassifier>()
            .Any(classifier => classifier.IsUniqueViolation(exception))
        ?? false;

    public Dictionary<string, (Type Type, object? OriginalValue, object? CurrentValue)> GetChangesFor(
        object entity, bool isNewEntity = false)
    {
        var trackedEntry = ChangeTracker.Entries().FirstOrDefault(x => x.Entity == entity);

        if (trackedEntry == null)
        {
            throw new ArgumentException("Entity is not being tracked by this context", nameof(entity));
        }

        var result = new Dictionary<string, (Type, object?, object?)>();

        foreach (var property in trackedEntry.Properties.OrderBy(p => p.Metadata.Name))
        {
            if (property.Metadata.IsShadowProperty())
                continue;

            var original = property.OriginalValue;
            var current = property.CurrentValue;

            if (isNewEntity)
            {
                if (current is null ||
                    current is false ||
                    (current is string s && string.IsNullOrEmpty(s)) ||
                    (current is DateTimeOffset dto && dto == default))
                {
                    continue;
                }
                result[property.Metadata.Name] = (property.Metadata.ClrType, null, current);
            }
            else
            {
                if (!Equals(original, current))
                {
                    result[property.Metadata.Name] = (property.Metadata.ClrType, original, current);
                }
            }
        }

        return result;
    }

    #endregion

    #region Transaction Management

    /// <summary>
    /// Starts a new transaction.
    /// </summary>
    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_currentTransaction != null)
        {
            throw new InvalidOperationException("A transaction is already in progress");
        }

        _currentTransaction = await Database.BeginTransactionAsync(cancellationToken);
    }

    /// <summary>
    /// Commits the current transaction.
    /// </summary>
    public async Task CommitTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_currentTransaction == null)
        {
            throw new InvalidOperationException("No transaction to commit");
        }

        try
        {
            await SaveChangesAsync(cancellationToken);
            await _currentTransaction.CommitAsync(cancellationToken);
            await DisposeTransactionAsync();
        }
        catch (Exception exception)
        {
            await NotifySaveFailedAsync(exception, CancellationToken.None);
            try
            {
                await RollbackTransactionAsync(CancellationToken.None);
            }
            catch
            {
                // Preserve the original save or commit failure.
            }
            throw;
        }

        var isRelational = Database.IsRelational();
        foreach (var hook in GetLifecycleHooks())
            await hook.OnTransactionCommittedAsync(this, isRelational, cancellationToken);
    }

    /// <summary>
    /// Rolls back the current transaction.
    /// </summary>
    public async Task RollbackTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_currentTransaction == null)
            return;

        try
        {
            await _currentTransaction.RollbackAsync(cancellationToken);
        }
        finally
        {
            await DisposeTransactionAsync();
        }

        var isRelational = Database.IsRelational();
        foreach (var hook in GetLifecycleHooks())
            await hook.OnTransactionRolledBackAsync(this, isRelational, cancellationToken);
    }

    public bool HasActiveTransaction => _currentTransaction != null;

    /// <summary>
    /// Gets the current transaction if exists.
    /// </summary>
    public IDbContextTransaction? GetCurrentTransaction() => _currentTransaction;
    #endregion

    #region Helper Methods

    public bool HasPendingChanges() => ChangeTracker.HasChanges();

    public int GetPendingChangesCount() => ChangeTracker.Entries()
        .Count(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

    public void DiscardChanges()
    {
        var entries = ChangeTracker
            .Entries()
            .ToList();

        foreach (var entry in entries)
        {
            // 1. Clear domain events to prevent them from firing in future saves
            if (entry.Entity is IHasDomainEvents entityWithEvents)
            {
                entityWithEvents.ClearDomainEvents();
            }

            // 2. Reset tracked state without touching unchanged/detached entries.
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                entry.State = entry.State == EntityState.Added
                    ? EntityState.Detached
                    : EntityState.Unchanged;
            }
        }

        foreach (var hook in GetLifecycleHooks())
            hook.OnChangesDiscarded(this);
    }

    #endregion

    #region Dispose Management

    public override void Dispose()
    {
        try
        {
            DisposeTransaction();
        }
        finally
        {
            base.Dispose();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await DisposeTransactionAsync();
        }
        finally
        {
            await base.DisposeAsync();
        }
    }

    private void DisposeTransaction()
    {
        try
        {
            _currentTransaction?.Dispose();
        }
        finally
        {
            _currentTransaction = null;
        }
    }

    private async ValueTask DisposeTransactionAsync()
    {
        if (_currentTransaction != null)
        {
            try
            {
                await _currentTransaction.DisposeAsync();
            }
            finally
            {
                _currentTransaction = null;
            }
        }
    }

    #endregion
}
