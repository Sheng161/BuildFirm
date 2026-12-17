using System.Linq.Expressions;
using BuildFirm.Application;
using BuildFirm.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BuildFirm.Infrastructure;

public sealed class FirmContext(DbContextOptions<FirmContext> options) : DbContext(options), IDataSession
{
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<ConstructionProject>().HasIndex(p => p.Code).IsUnique();
        model.Entity<Contract>().HasIndex(c => c.Number).IsUnique();
        model.Entity<WorkOrder>().HasIndex(w => w.Number).IsUnique();
        model.Entity<WorkOrder>().HasIndex(w => new { w.ProjectId, w.Status, w.StartsUtc });
        model.Entity<AcceptanceAct>().HasIndex(a => a.Number).IsUnique();
        model.Entity<AcceptanceAct>().HasIndex(a => a.WorkOrderId).IsUnique();
        model.Entity<Invoice>().HasIndex(i => i.Number).IsUnique();
        model.Entity<Invoice>().HasIndex(i => i.ActId).IsUnique();
        model.Entity<Payment>().HasIndex(p => p.Reference).IsUnique();
        model.Entity<MaterialBatch>().HasIndex(b => b.Code).IsUnique();
        model.Entity<StockMovement>().HasIndex(m => m.Reference).IsUnique();
        model.Entity<UserAccount>().HasIndex(u => u.Login).IsUnique();
        model.Entity<LoginAttempt>().HasIndex(a => a.LoginKey).IsUnique();
        model.Entity<MaterialBatch>().ToTable(t => t.HasCheckConstraint("CK_Batch_Stock",
            "\"OnHand\" >= 0 AND \"Reserved\" >= 0 AND \"Reserved\" <= \"OnHand\""));

        model.Entity<ConstructionProject>().HasOne<Customer>().WithMany().HasForeignKey(p => p.CustomerId);
        model.Entity<Contract>().HasOne<Customer>().WithMany().HasForeignKey(c => c.CustomerId);
        model.Entity<Contract>().HasOne<ConstructionProject>().WithMany().HasForeignKey(c => c.ProjectId);
        model.Entity<WorkOrder>().HasOne<Contract>().WithMany().HasForeignKey(w => w.ContractId);
        model.Entity<WorkOrder>().HasOne<ConstructionProject>().WithMany().HasForeignKey(w => w.ProjectId);
        model.Entity<AcceptanceAct>().HasOne<WorkOrder>().WithMany().HasForeignKey(a => a.WorkOrderId);
        model.Entity<Invoice>().HasOne<AcceptanceAct>().WithMany().HasForeignKey(i => i.ActId);
        model.Entity<Invoice>().HasOne<Contract>().WithMany().HasForeignKey(i => i.ContractId);
        model.Entity<Payment>().HasOne<Invoice>().WithMany().HasForeignKey(p => p.InvoiceId);
        model.Entity<MaterialBatch>().HasOne<Material>().WithMany().HasForeignKey(b => b.MaterialId);
        model.Entity<StockMovement>().HasOne<MaterialBatch>().WithMany().HasForeignKey(m => m.BatchId);
        model.Entity<StockMovement>().HasOne<WorkOrder>().WithMany().HasForeignKey(m => m.WorkOrderId);
        model.Entity<BudgetRequest>().HasOne<ConstructionProject>().WithMany().HasForeignKey(b => b.ProjectId);
        model.Entity<AuditEntry>().HasOne<UserAccount>().WithMany().HasForeignKey(a => a.UserId);
    }

    public Task<List<T>> ListAsync<T>(Expression<Func<T, bool>>? filter = null) where T : Entity =>
        filter is null ? Set<T>().ToListAsync() : Set<T>().Where(filter).ToListAsync();

    async Task<T?> IDataSession.FindAsync<T>(int id) where T : class => await Set<T>().FindAsync(id);
    void IDataSession.Add<T>(T entity) => Set<T>().Add(entity);
    Task IDataSession.SaveAsync() => SaveChangesAsync();
}

public sealed class SqliteFirmStore(IDbContextFactory<FirmContext> factory) : IFirmStore
{
    public Task<T> ReadAsync<T>(Func<IDataSession, Task<T>> query) => Task.Run(async () =>
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.OpenConnectionAsync();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        await using var transaction = connection.BeginTransaction(deferred: true);
        await using var enlisted = await db.Database.UseTransactionAsync(transaction);
        var result = await query(db);
        await transaction.CommitAsync();
        return result;
    });

    public Task<T> WriteAsync<T>(Func<IDataSession, Task<T>> action) => Task.Run(async () =>
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.OpenConnectionAsync();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        // Take SQLite's writer lock before reading balances, intervals or document state.
        await using var transaction = connection.BeginTransaction(deferred: false);
        await using var enlisted = await db.Database.UseTransactionAsync(transaction)
            ?? throw new InvalidOperationException("SQLite transaction could not be enlisted.");
        try
        {
            var result = await action(db);
            await db.SaveChangesAsync();
            await enlisted.CommitAsync();
            return result;
        }
        catch (Exception operationError)
        {
            try { await enlisted.RollbackAsync(); }
            catch (Exception rollbackError)
            {
                throw new AggregateException("The operation and its rollback failed.", operationError, rollbackError);
            }
            throw;
        }
    });
}
