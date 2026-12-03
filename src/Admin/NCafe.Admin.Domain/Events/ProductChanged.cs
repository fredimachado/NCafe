using NCafe.Core.Domain;

namespace NCafe.Admin.Domain.Events;

// The whole product after an edit, so one revision describes it completely.
public sealed record ProductChanged : Event
{
    public ProductChanged(Guid id, string name, string description, decimal price)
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
