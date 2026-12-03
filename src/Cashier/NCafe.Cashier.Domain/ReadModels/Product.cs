using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.ReadModels;

// An entry of the catalog kept from Admin's product messages. Version: Admin's revision of this entry.
public sealed class Product : AggregateReadModel
{
    public string Name { get; set; }
    public string Description { get; set; }
    public decimal Price { get; set; }
    public bool IsDeleted { get; set; }
}
