using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace ThingsBooksy.Shared.Infrastructure.Postgres;

public abstract class PostgresUnitOfWork<T> : IUnitOfWork where T : DbContext
{
    private readonly T _dbContext;

    protected PostgresUnitOfWork(T dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task ExecuteAsync(Func<Task> action)
    {
        // Joins a transaction that is already open on this DbContext (e.g. the inbox transaction of a
        // receiving module); its owner saves and commits.
        if (_dbContext.Database.CurrentTransaction is not null)
        {
            await action();
            return;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        try
        {
            await action();
            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();
            throw;
        }
    }
}