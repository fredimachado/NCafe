using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.ReadModels;

public sealed class Product : AggregateReadModel
{
    public string Name { get; set; }
    public decimal Price { get; set; }
    public bool IsDeleted { get; set; }
}
