namespace NCafe.Core.ReadModels;

public interface IReadModelRepository<T> where T : ReadModel
{
    // Null when absent.
    Task<T> GetById(Guid id);
    Task<IReadOnlyList<T>> GetAll();
}
