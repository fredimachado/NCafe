using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.ValueObjects;

namespace NCafe.Cashier.Domain.Tests.ValueObjects;

public class CustomerTests
{
    // The name is called out at pickup, so spaces around it don't count towards the two characters.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("  ")]
    [InlineData(" \t\n ")]
    [InlineData(" A ")]
    public void Create_WithFewerThanTwoCharactersBesidesSurroundingSpaces_Throws(string name)
    {
        Should.Throw<InvalidCustomerNameException>(() => new Customer(name)).Message
              .ShouldBe("The customer name must have at least 2 characters.");
    }

    [Theory]
    [InlineData("Ana", "Ana")]
    [InlineData("  Ana ", "Ana")]
    [InlineData(" Ana Lima\t", "Ana Lima")]
    public void Create_StoresTheNameWithoutSurroundingSpaces(string name, string expected)
    {
        new Customer(name).Name.ShouldBe(expected);
    }

    [Fact]
    public void Customers_WithTheSameNameApartFromSurroundingSpaces_AreEqual()
    {
        new Customer(" Ana ").ShouldBe(new Customer("Ana"));
    }
}
