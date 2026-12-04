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
    Abandoned,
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
    RefundFailed,
    Refunded,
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

    // Set by OrderChargeRequested and cleared by the attempt's answer: while it is set, the gateway may hold money for it.
    public RequestedCharge UnresolvedCharge { get; private set; }
    public string PaymentReference { get; private set; }
    public decimal PaidAmount { get; private set; }
    public int RefundAttempts { get; private set; }
    public string RefundFailureReason { get; private set; }
    // 0 for the original preparation, n for the nth remake. Cashier assigns it; Barista's progress messages echo it.
    public int Remake { get; private set; }

    public bool OwesRefund => Status == OrderStatus.Canceled && Payment is PaymentStatus.Paid or PaymentStatus.RefundFailed;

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
        // OrderItemRemoved subtracts its quantity: a negative one would add units.
        Guard.Against.NegativeOrZero(quantity, exceptionCreator: () => new InvalidOrderItemQuantityException(quantity));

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

    // Null when the order is paid. The request is stored before the gateway is asked, so an answer lost after that is
    // found again. While an attempt is unresolved it is returned unchanged, with its stored token, and nothing is
    // raised: the gateway answers its first result only for the same key and token.
    public RequestedCharge RequestCharge(PaymentToken token, DateTimeOffset requestedAt)
    {
        Guard.Against.Null(token);
        Guard.Against.Default(requestedAt);

        // Before the Paid check: a canceled order's money is being returned, so a repeat pay is refused, not answered Paid.
        if (Status is OrderStatus.Canceled or OrderStatus.Abandoned)
        {
            throw new CannotPayOrderException(Id);
        }

        if (Payment == PaymentStatus.Paid)
        {
            return null;
        }

        if (!IsPayable)
        {
            throw new CannotPayOrderException(Id);
        }

        if (UnresolvedCharge is not null)
        {
            return UnresolvedCharge;
        }

        // The attempt advances only when an answer is stored.
        var charge = NextCharge;
        RaiseEvent(new OrderChargeRequested(Id, charge.Attempt, charge.Amount, token.Value, requestedAt));
        return UnresolvedCharge;
    }

    public bool AwaitsPayment(PaymentCharge charge) => UnresolvedCharge?.Charge == charge;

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

    // A cart is abandoned; a placed order, also a completed one not yet handed over, is canceled and its drink written off.
    public void Cancel(DateTimeOffset canceledAt)
    {
        Guard.Against.Default(canceledAt);

        // The gateway may hold money for this attempt. Its answer is stored first, so the refund is decided on facts.
        if (UnresolvedCharge is { } unresolved)
        {
            throw new InvalidOperationException(
                $"Order '{Id}' has an unresolved charge (attempt {unresolved.Charge.Attempt}); record its answer before canceling.");
        }

        switch (Status)
        {
            case OrderStatus.New:
                RaiseEvent(new OrderAbandoned(Id, canceledAt));
                return;
            case OrderStatus.Placed or OrderStatus.Preparing or OrderStatus.Completed:
                RaiseEvent(new OrderCanceled(Id, canceledAt));
                return;
            case OrderStatus.Abandoned or OrderStatus.Canceled:
                return;
            default:
                throw new CannotCancelOrderException(Id);
        }
    }

    // Null when nothing is owed: the order was never paid, or the refund is recorded.
    public RefundCharge RefundFor()
    {
        if (Status != OrderStatus.Canceled)
        {
            throw new CannotRefundOrderException(Id);
        }

        return OwesRefund ? NextRefund : null;
    }

    public bool AwaitsRefund(RefundCharge refund) => OwesRefund && refund == NextRefund;

    public void RecordRefund(RefundCharge refund, RefundResult result, DateTimeOffset at)
    {
        Guard.Against.Null(refund);
        Guard.Against.Null(result);
        Guard.Against.Default(at);

        if (!AwaitsRefund(refund))
        {
            throw new ArgumentException($"Order '{Id}' does not await refund attempt {refund.Attempt}.", nameof(refund));
        }

        RaiseEvent(result switch
        {
            RefundResult.Refunded refunded => new OrderRefunded(Id, refund.Attempt, refund.Amount, Guard.Against.NullOrEmpty(refunded.Reference), at),
            RefundResult.Failed failed => new OrderRefundFailed(Id, refund.Attempt, refund.Amount, Guard.Against.NullOrEmpty(failed.Reason), at),
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        });
    }

    // The attempt advances only when an answer is stored, so a lost save repeats the same key.
    private RefundCharge NextRefund => new(Id, RefundAttempts + 1, PaidAmount, PaymentReference);

    // Completed: the drink came out wrong before pickup. HandedOver: the customer brought it back. The order goes back to
    // Placed under the next remake number, so Barista makes it again; payment is untouched, so there is no second charge.
    public void RequestRemake(DateTimeOffset requestedAt)
    {
        Guard.Against.Default(requestedAt);

        if (Status is not (OrderStatus.Completed or OrderStatus.HandedOver))
        {
            throw new CannotRemakeOrderException(Id);
        }

        RaiseEvent(new OrderRemakeRequested(Id, Remake + 1, requestedAt));
    }

    // Barista's progress messages carry the remake they belong to; one from an earlier preparation changes nothing.
    // Within one remake an order moves forward from Placed to Preparing, Completed and HandedOver; the messages can arrive
    // out of order or be redelivered, so a step already reached or passed changes nothing, including after hand-over.
    // Barista may also start or finish a drink before it hears of a cancel; that drink is written off, so progress on a
    // canceled order changes nothing either.
    public void StartPreparation(DateTimeOffset startedAt, int remake)
    {
        Guard.Against.Default(startedAt);
        if (!IsCurrentRemake(remake))
        {
            return;
        }

        switch (Status)
        {
            case OrderStatus.Placed:
                RaiseEvent(new OrderPreparationStarted(Id, startedAt));
                return;
            case OrderStatus.Preparing or OrderStatus.Completed or OrderStatus.HandedOver or OrderStatus.Canceled:
                return;
            default:
                // New and Abandoned: Barista never heard of a cart.
                throw new CannotPrepareOrderException(Id);
        }
    }

    public void Complete(DateTimeOffset completedAt, int remake)
    {
        Guard.Against.Default(completedAt);
        if (!IsCurrentRemake(remake))
        {
            return;
        }

        switch (Status)
        {
            case OrderStatus.Placed or OrderStatus.Preparing:
                RaiseEvent(new OrderCompleted(Id, completedAt));
                return;
            case OrderStatus.Completed or OrderStatus.HandedOver or OrderStatus.Canceled:
                return;
            default:
                throw new CannotPrepareOrderException(Id);
        }
    }

    private bool IsCurrentRemake(int remake)
    {
        Guard.Against.Negative(remake);

        // Barista learns a remake number only from Cashier's own stored request, so a higher one is a broken message:
        // ArgumentOutOfRangeException is permanent, so the consumer dead-letters it.
        if (remake > Remake)
        {
            throw new ArgumentOutOfRangeException(nameof(remake), remake, $"Order '{Id}' has no remake {remake}; its latest is {Remake}.");
        }

        // Lower: an earlier preparation's late or repeated message. That drink was replaced by the remake.
        return remake == Remake;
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

    private void Apply(OrderRemakeRequested @event)
    {
        Status = OrderStatus.Placed;
        Remake = @event.Remake;
    }

    private void Apply(OrderAbandoned @event) => Status = OrderStatus.Abandoned;

    private void Apply(OrderCanceled @event) => Status = OrderStatus.Canceled;

    private void Apply(OrderChargeRequested @event) =>
        UnresolvedCharge = new RequestedCharge(
            new PaymentCharge(Id, @event.Attempt, @event.Amount), new PaymentToken(@event.PaymentToken));

    private void Apply(OrderPaid @event)
    {
        Payment = PaymentStatus.Paid;
        PaymentAttempts = @event.Attempt;
        PaymentReference = @event.Reference;
        PaidAmount = @event.Amount;
        UnresolvedCharge = null;
    }

    private void Apply(OrderPaymentDeclined @event)
    {
        Payment = PaymentStatus.Declined;
        PaymentAttempts = @event.Attempt;
        UnresolvedCharge = null;
    }

    private void Apply(OrderRefunded @event)
    {
        Payment = PaymentStatus.Refunded;
        RefundAttempts = @event.Attempt;
        RefundFailureReason = null;
    }

    private void Apply(OrderRefundFailed @event)
    {
        Payment = PaymentStatus.RefundFailed;
        RefundAttempts = @event.Attempt;
        RefundFailureReason = @event.Reason;
    }
}
