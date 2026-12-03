using NCafe.Core.Domain;

namespace NCafe.Admin.Domain.Events;

public sealed record ProductCreated : Event
{
    public ProductCreated(Guid id, string name, string description, decimal price)
    {
        Id = id;
        Name = name;
        Description = description;
        Price = price;
    }

    public string Name { get; }
    public string Description { get; }
    public decimal Price { get; }
}
