﻿using NCafe.Admin.Domain.Entities;
using NCafe.Admin.Domain.Events;
using NCafe.Admin.Domain.Exceptions;

namespace NCafe.Admin.Domain.Tests.Entities;

public class ProductTests
{
    [Fact]
    public void GivenNewProductCreated_ShouldHaveAppliedProductCreatedEvent()
    {
        // Arrange
        var id = Guid.NewGuid();
        var name = "Latte";
        var price = 3m;

        // Act
        var product = new Product(id, name, "Espresso and steamed milk", price);

        // Assert
        var @event = product.GetPendingEvents().ShouldHaveSingleItem();
        @event.ShouldBeOfType<ProductCreated>();

        product.Id.ShouldBe(id);
        product.Name.ShouldBe(name);
        product.Price.ShouldBe(price);
    }

    [Fact]
    public void Create_RaisesProductCreatedWithTheDescription()
    {
        var product = new Product(Guid.NewGuid(), "Latte", "Espresso and steamed milk", 3m);

        var created = product.GetPendingEvents().ShouldHaveSingleItem().ShouldBeOfType<ProductCreated>();
        created.Description.ShouldBe("Espresso and steamed milk");
        product.Description.ShouldBe("Espresso and steamed milk");
    }

    [Fact]
    public void Create_WithoutDescription_HasAnEmptyDescription()
    {
        var product = new Product(Guid.NewGuid(), "Latte", null, 3m);

        product.GetPendingEvents().ShouldHaveSingleItem().ShouldBeOfType<ProductCreated>().Description.ShouldBe("");
        product.Description.ShouldBe("");
    }

    [Fact]
    public void Create_WithADescriptionLongerThan200_ThrowsInvalidProductDescription()
    {
        var create = () => new Product(Guid.NewGuid(), "Latte", new string('x', 201), 3m);

        create.ShouldThrow<InvalidProductDescriptionException>().Message
              .ShouldBe("The product description must be at most 200 characters.");
    }

    [Fact]
    public void Create_WithANameOf100Characters_Succeeds()
    {
        var name = new string('x', 100);

        var product = new Product(Guid.NewGuid(), name, "", 3m);

        product.GetPendingEvents().ShouldHaveSingleItem().ShouldBeOfType<ProductCreated>().Name.ShouldBe(name);
    }

    // The Admin form's limit (product-dialog.tsx): a direct API call cannot store a longer name than the form allows.
    [Fact]
    public void Create_WithANameLongerThan100_ThrowsInvalidProductName()
    {
        var create = () => new Product(Guid.NewGuid(), new string('x', 101), "", 3m);

        create.ShouldThrow<InvalidProductNameException>().Message
              .ShouldBe("The product name must be at most 100 characters.");
    }

    [Fact]
    public void Change_RaisesProductChangedWithTheWholeNewState_AtTheNextRevision()
    {
        var id = Guid.NewGuid();
        var product = new Product(id, "Latte", "Espresso and steamed milk", 3m);

        product.Change("Flat white", "Velvet milk", 4.2m);

        product.GetPendingEvents().Count.ShouldBe(2);
        var changed = product.GetPendingEvents().Last().ShouldBeOfType<ProductChanged>();
        (changed.Id, changed.Name, changed.Description, changed.Price).ShouldBe((id, "Flat white", "Velvet milk", 4.2m));
        (product.Name, product.Description, product.Price).ShouldBe(("Flat white", "Velvet milk", 4.2m));
    }

    public static TheoryData<string, string, decimal, Type> InvalidChanges => new()
    {
        { "", "Velvet milk", 4m, typeof(InvalidProductNameException) },
        { new string('x', 101), "Velvet milk", 4m, typeof(InvalidProductNameException) },
        { "Flat white", "Velvet milk", 0m, typeof(InvalidProductPriceException) },
        { "Flat white", new string('x', 201), 4m, typeof(InvalidProductDescriptionException) },
    };

    [Theory]
    [MemberData(nameof(InvalidChanges))]
    public void Change_WithInvalidInput_Throws_AndRaisesNothing(string name, string description, decimal price, Type expected)
    {
        var product = new Product(Guid.NewGuid(), "Latte", "Espresso and steamed milk", 3m);

        Should.Throw(() => product.Change(name, description, price), expected);

        product.GetPendingEvents().ShouldHaveSingleItem().ShouldBeOfType<ProductCreated>();
        (product.Name, product.Description, product.Price).ShouldBe(("Latte", "Espresso and steamed milk", 3m));
    }

    public static TheoryData<string> ActionsAfterADelete => ["Change", "Delete"];

    // Cashier's catalog relies on it: the delete is a product's last revision, so its tombstone outranks every create
    // and edit.
    [Theory]
    [MemberData(nameof(ActionsAfterADelete))]
    public void NothingFollowsADelete(string action)
    {
        var product = new Product(Guid.NewGuid(), "Latte", "Espresso and steamed milk", 3m);
        product.Delete();

        Action act = action == "Change" ? () => product.Change("Flat white", "", 4m) : product.Delete;

        act.ShouldThrow<ProductNotFound>();
        product.GetPendingEvents().Count.ShouldBe(2);
        product.GetPendingEvents().Last().ShouldBeOfType<ProductDeleted>();
    }
}
