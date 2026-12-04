using Ardalis.GuardClauses;
using NCafe.Admin.Domain.Events;
using NCafe.Admin.Domain.Exceptions;
using NCafe.Core.Domain;

namespace NCafe.Admin.Domain.Entities;

public sealed class Product : AggregateRoot
{
    // The Admin form (product-dialog.tsx in NCafe.Web) caps both fields the same way.
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 200;

    private Product()
    {
    }

    public Product(Guid id, string name, string description, decimal price)
    {
        Guard.Against.Default(id);
        RaiseEvent(new ProductCreated(id, name, Validate(name, description, price), price));
    }

    public string Name { get; private set; }
    public string Description { get; private set; }
    public decimal Price { get; private set; }
    public bool IsDeleted { get; private set; }

    // An edit states the whole product. An unchanged edit still raises an event: the SPA disables Save until a field
    // changes, and an equal state is harmless to Cashier.
    public void Change(string name, string description, decimal price)
    {
        EnsureNotDeleted();
        RaiseEvent(new ProductChanged(Id, name, Validate(name, description, price), price));
    }

    public void Delete()
    {
        EnsureNotDeleted();
        RaiseEvent(new ProductDeleted(Id));
    }

    // ProductDeleted is the last event of a product stream. Cashier's catalog relies on it: the delete has the highest
    // revision, so its tombstone outranks every create and edit. A restore would need its own rule there.
    private void EnsureNotDeleted()
    {
        if (IsDeleted)
        {
            throw new ProductNotFound(Id);
        }
    }

    // Returns the description to store: none is "".
    private static string Validate(string name, string description, decimal price)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidProductNameException();
        }

        if (name.Length > MaxNameLength)
        {
            throw new InvalidProductNameException(MaxNameLength);
        }

        if (price <= 0)
        {
            throw new InvalidProductPriceException(price);
        }

        description ??= "";
        if (description.Length > MaxDescriptionLength)
        {
            throw new InvalidProductDescriptionException(MaxDescriptionLength);
        }

        return description;
    }

    private void Apply(ProductCreated @event)
    {
        Id = @event.Id;
        Name = @event.Name;
        Description = @event.Description;
        Price = @event.Price;
    }

    private void Apply(ProductChanged @event)
    {
        Name = @event.Name;
        Description = @event.Description;
        Price = @event.Price;
    }

    private void Apply(ProductDeleted _)
    {
        IsDeleted = true;
    }
}
