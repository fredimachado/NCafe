using Ardalis.GuardClauses;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Entities;

internal enum OrderStatus
{
    New,
    Canceled,
    Placed,
    Preparing,
    Completed,
    HandedOver
}

internal enum PaymentStatus
{
    Unpaid,
    Declined,
    Paid,
}

internal sealed class Order : AggregateRoot
{
    private Order()
    {
    }

    private readonly List<OrderItem> _items = [];

    public Order(Guid id, string createdBy, DateTimeOffset createdAt)
    {
        Guard.Against.Default(id);
        Guard.Against.NullOrEmpty(createdBy, exceptionCreator: () => new InvalidOrderCreatorException());
        Guard.Against.Default(createdAt);

        RaiseEvent(new OrderCreated(id, createdBy, createdAt));
    }

    public OrderStatus Status { get; private set; }
    public PaymentStatus Payment { get; private set; }
    public int PaymentAttempts { get; private set; }
    public string CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset PlacedAt { get; private set; }
    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();
    public Customer Customer { get; private set; }
    public decimal Total { get; private set; }

    public void AddItem(OrderItem orderItem)
    {
        Guard.Against.Null(orderItem);

        if (Status != OrderStatus.New)
        {
            throw new CannotAddItemToOrderException(Id, orderItem.ProductId);
        }

        // A line keeps the name and price it was first added with: more units of it are added at that price.
        var line = _items.FirstOrDefault(i => i.ProductId == orderItem.ProductId);
        var (name, price) = line is null ? (orderItem.Name, orderItem.Price) : (line.Name, line.Price);
        RaiseEvent(new OrderItemAdded(Id, orderItem.ProductId, orderItem.Quantity, name, price));
    }

    public void RemoveItem(Guid productId, int quantity)
    {
        if (Status != OrderStatus.New)
        {
            throw new CannotRemoveItemFromOrderException(Id, productId);
        }

        var item = Items.FirstOrDefault(i => i.ProductId == productId);

        if (item is null)
        {
            throw new OrderItemNotFoundException(Id, productId);
        }

        if (item.Quantity < quantity)
        {
            throw new CannotRemoveMoreItemsThanOrderedException(Id, productId, quantity);
        }

        RaiseEvent(new OrderItemRemoved(Id, productId, quantity));
    }

    public void PlaceOrder(Customer customer, DateTimeOffset placedAt)
    {
        Guard.Against.Null(customer, exceptionCreator: () => new InvalidCustomerNameException());

        if (Status != OrderStatus.New)
        {
            throw new CannotPlaceOrderException(Id);
        }

        if (Items.Count == 0)
        {
            throw new CannotPlaceEmptyOrderException(Id);
        }

        var items = _items.Select(i => new OrderPlacedItem(i.ProductId, i.Name, i.Quantity, i.Price)).ToArray();
        RaiseEvent(new OrderPlaced(Id, customer, placedAt, items, Total));
    }

    public PaymentCharge ChargeFor()
    {
        if (Payment == PaymentStatus.Paid)
        {
            return null;
        }

        if (!IsPayable)
        {
            throw new CannotPayOrderException(Id);
        }

        return NextCharge;
    }

    public bool AwaitsPayment(PaymentCharge charge) => Payment != PaymentStatus.Paid && IsPayable && charge == NextCharge;

    public void RecordPayment(PaymentCharge charge, PaymentResult result, DateTimeOffset at)
    {
        Guard.Against.Null(charge);
        Guard.Against.Null(result);
        Guard.Against.Default(at);

        if (!AwaitsPayment(charge))
        {
            throw new ArgumentException($"Order '{Id}' does not await payment attempt {charge.Attempt}.", nameof(charge));
        }

        RaiseEvent(result switch
        {
            PaymentResult.Approved approved => new OrderPaid(Id, charge.Attempt, charge.Amount, Guard.Against.NullOrEmpty(approved.Reference), at),
            PaymentResult.Declined declined => new OrderPaymentDeclined(Id, charge.Attempt, charge.Amount, Guard.Against.NullOrEmpty(declined.Reason), at),
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        });
    }

    private bool IsPayable => Status is OrderStatus.Placed or OrderStatus.Preparing or OrderStatus.Completed;
    private PaymentCharge NextCharge => new(Id, PaymentAttempts + 1, Total);

    // An order moves forward from Placed to Preparing, Completed and HandedOver. Barista's messages can arrive out
    // of order or be redelivered, so a step already reached or passed changes nothing, including after hand-over.
    public void StartPreparation(DateTimeOffset startedAt)
    {
        Guard.Against.Default(startedAt);

        switch (Status)
        {
            case OrderStatus.Placed:
                RaiseEvent(new OrderPreparationStarted(Id, startedAt));
                return;
            case OrderStatus.Preparing or OrderStatus.Completed or OrderStatus.HandedOver:
                return;
            default:
                // New, and Canceled until 6.3 decides what progress means for a canceled order.
                throw new CannotPrepareOrderException(Id);
        }
    }

    public void Complete(DateTimeOffset completedAt)
    {
        Guard.Against.Default(completedAt);

        switch (Status)
        {
            case OrderStatus.Placed or OrderStatus.Preparing:
                RaiseEvent(new OrderCompleted(Id, completedAt));
                return;
            case OrderStatus.Completed or OrderStatus.HandedOver:
                return;
            default:
                throw new CannotPrepareOrderException(Id);
        }
    }

    public void HandOver(DateTimeOffset handedOverAt)
    {
        Guard.Against.Default(handedOverAt);

        switch (Status)
        {
            case OrderStatus.Completed when Payment != PaymentStatus.Paid:
                throw new CannotHandOverUnpaidOrderException(Id);
            case OrderStatus.Completed:
                RaiseEvent(new OrderHandedOver(Id, handedOverAt));
                return;
            case OrderStatus.HandedOver:
                return;
            default:
                throw new CannotHandOverOrderException(Id);
        }
    }

    private void Apply(OrderCreated @event)
    {
        Id = @event.Id;
        Status = OrderStatus.New;
        CreatedBy = @event.CreatedBy;
        CreatedAt = @event.CreatedAt;
    }

    private void Apply(OrderItemAdded @event)
    {
        var item = _items.FirstOrDefault(i => i.ProductId == @event.ProductId);
        if (item is not null)
        {
            item.IncreaseQuantity(@event.Quantity);
            Total = Items.Sum(i => i.Total);
            return;
        }

        _items.Add(new OrderItem(@event.ProductId, @event.Name, @event.Quantity, @event.Price));
        Total = Items.Sum(i => i.Total);
    }

    private void Apply(OrderItemRemoved @event)
    {
        var item = _items.First(i => i.ProductId == @event.ProductId);
        if (item.Quantity == @event.Quantity)
        {
            _items.Remove(item);
            Total = Items.Sum(i => i.Total);
            return;
        }
        item.DecreaseQuantity(@event.Quantity);
        Total = Items.Sum(i => i.Total);
    }

    private void Apply(OrderPlaced @event)
    {
        Status = OrderStatus.Placed;
        Customer = @event.Customer;
        PlacedAt = @event.PlacedAt;
    }

    private void Apply(OrderPreparationStarted @event) => Status = OrderStatus.Preparing;

    private void Apply(OrderCompleted @event) => Status = OrderStatus.Completed;

    private void Apply(OrderHandedOver @event) => Status = OrderStatus.HandedOver;

    private void Apply(OrderPaid @event)
    {
        Payment = PaymentStatus.Paid;
        PaymentAttempts = @event.Attempt;
    }

    private void Apply(OrderPaymentDeclined @event)
    {
        Payment = PaymentStatus.Declined;
        PaymentAttempts = @event.Attempt;
    }
}
