using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Noetrum.Persistence;

/// <summary>
/// One database transaction across several modules' contexts, for work that must be saved in all of them or in none.
/// Every module's schema is in the same database, so the contexts share the first one's connection. Each module's own
/// services keep working unchanged: their <c>SaveChanges</c> joins the transaction, and nothing is kept until
/// <see cref="CommitAsync"/>. Use contexts that haven't started a transaction, and don't use them after disposal.
/// </summary>
public sealed class SharedTransaction : IAsyncDisposable
{
    private readonly IReadOnlyList<ModuleDbContext> _contexts;
    private readonly IDbContextTransaction _transaction;

    private SharedTransaction(IReadOnlyList<ModuleDbContext> contexts, IDbContextTransaction transaction) =>
        (_contexts, _transaction) = (contexts, transaction);

    public static async Task<SharedTransaction> BeginAsync(IReadOnlyList<ModuleDbContext> contexts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentOutOfRangeException.ThrowIfZero(contexts.Count, nameof(contexts));

        var owner = contexts[0];
        var transaction = await owner.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var context in contexts.Skip(1))
            {
                context.Database.SetDbConnection(owner.Database.GetDbConnection());
                await context.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken);
            }
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }

        return new SharedTransaction(contexts, transaction);
    }

    public Task CreateSavepointAsync(string name, CancellationToken cancellationToken) => _transaction.CreateSavepointAsync(name, cancellationToken);

    /// <summary>Undoes what was saved since the savepoint, and forgets tracked entities, which no longer match the database.</summary>
    public async Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken)
    {
        ClearTracked();
        await _transaction.RollbackToSavepointAsync(name, cancellationToken);
    }

    /// <summary>Forgets tracked entities in every context, such as one that failed to save and would be tried again.</summary>
    public void ClearTracked()
    {
        foreach (var context in _contexts)
        {
            context.ChangeTracker.Clear();
        }
    }

    public Task CommitAsync(CancellationToken cancellationToken) => _transaction.CommitAsync(cancellationToken);

    /// <summary>Rolls back unless committed.</summary>
    public async ValueTask DisposeAsync()
    {
        ClearTracked();
        foreach (var context in _contexts.Skip(1))
        {
            await context.Database.UseTransactionAsync(null);
        }

        await _transaction.DisposeAsync();
    }
}
