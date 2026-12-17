using System.Linq.Expressions;
using BuildFirm.Domain;

namespace BuildFirm.Application;

public interface IDataSession
{
    Task<List<T>> ListAsync<T>(Expression<Func<T, bool>>? filter = null) where T : Entity;
    Task<T?> FindAsync<T>(int id) where T : Entity;
    void Add<T>(T entity) where T : Entity;
    Task SaveAsync();
}

public interface IFirmStore
{
    Task<T> ReadAsync<T>(Func<IDataSession, Task<T>> query);
    Task<T> WriteAsync<T>(Func<IDataSession, Task<T>> action);
}

public interface IRuntimeJournal
{
    string Path { get; }
    Task<string> ReadAsync();
}
