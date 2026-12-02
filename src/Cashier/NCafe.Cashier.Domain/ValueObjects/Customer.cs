using Ardalis.GuardClauses;
using NCafe.Cashier.Domain.Exceptions;

namespace NCafe.Cashier.Domain.ValueObjects;

public record Customer
{
    public Customer(string name)
    {
        Guard.Against.NullOrEmpty(name, exceptionCreator: () => new InvalidCustomerNameException());
        Guard.Against.StringTooShort(name, 2, exceptionCreator: () => new InvalidCustomerNameException());

        Name = name;
    }

    public string Name { get; }

    public static implicit operator Customer(string name) => new(name);
    public static implicit operator string(Customer customer) => customer.Name;
}
