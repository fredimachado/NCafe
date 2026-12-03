using Ardalis.GuardClauses;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Domain;

namespace NCafe.Barista.Domain.Entities;

public sealed class BaristaOrder : AggregateRoot
{
    private BaristaOrder()
    {
    }

    public BaristaOrder(Guid id, ValueObjects.OrderItem[] orderItems, string customer)
    {
        Guard.Against.Default(id);
        Guard.Against.NullOrEmpty(orderItems);
        Guard.Against.NullOrEmpty(customer);

        RaiseEvent(new OrderPlaced(id)
        {
            OrderItems = orderItems,
            Customer = customer,
            OrderPlacedAt = DateTimeOffset.UtcNow,
        });
    }

    public IReadOnlyCollection<ValueObjects.OrderItem> Items { get; private set; }
    public string Customer { get; private set; }
    public bool IsCompleted { get; private set; }
    public bool IsCanceled { get; private set; }
    public DateTimeOffset? CanceledAt { get; private set; }
    public DateTimeOffset? OrderPlacedAt { get; private set; }
    public DateTimeOffset? OrderPreparedAt { get; private set; }
    public DateTimeOffset? PreparationStartedAt { get; private set; }
    public int Remake { get; private set; }

    // The stream revision of the latest OrderRemakeRequested: the version screens send back to start or complete the
    // reopened ticket.
    public long RemakeVersion { get; private set; }

    public static BaristaOrder CanceledBeforePlaced(Guid id, DateTimeOffset canceledAt)
    {
        Guard.Against.Default(id);
        Guard.Against.Default(canceledAt);

        var order = new BaristaOrder();
        order.RaiseEvent(new OrderCanceledBeforePlaced(id, canceledAt));
        return order;
    }

    public void Cancel(DateTimeOffset canceledAt)
    {
        Guard.Against.Default(canceledAt);
        if (IsCanceled)
        {
            return;
        }

        RaiseEvent(new OrderCanceled(Id, canceledAt));
    }

    public void RequestRemake(int remake, DateTimeOffset requestedAt)
    {
        Guard.Against.NegativeOrZero(remake);
        Guard.Against.Default(requestedAt);

        // Canceled: Barista already wrote the drink off. Same or lower: a redelivery, or a remake a later one replaced.
        if (IsCanceled || remake <= Remake)
        {
            return;
        }

        RaiseEvent(new OrderRemakeRequested(Id, remake, requestedAt));
    }

    // Open at that remake and untouched since the remake reopened it.
    public bool IsReopenedFor(int remake) =>
        remake > 0 && remake == Remake && !IsCanceled && !IsCompleted && PreparationStartedAt is null;

    // Once per remake, and never after completion or cancel. Completing does not require a start.
    public void StartPreparation()
    {
        if (IsCanceled)
        {
            throw new CannotPrepareCanceledOrderException(Id);
        }

        if (IsCompleted)
        {
            throw new CannotStartPreparationException(Id);
        }

        if (PreparationStartedAt is not null)
        {
            return;
        }

        RaiseEvent(new OrderPreparationStarted(Id, Remake));
    }

    public void CompletePreparation()
    {
        if (IsCanceled)
        {
            throw new CannotPrepareCanceledOrderException(Id);
        }

        if (IsCompleted)
        {
            return;
        }

        RaiseEvent(new OrderPrepared(Id, Remake));
    }

    private void Apply(OrderPlaced @event)
    {
        Id = @event.Id;
        Items = @event.OrderItems;
        Customer = @event.Customer;
        OrderPlacedAt = @event.OrderPlacedAt;
        IsCompleted = false;
    }

    private void Apply(OrderPreparationStarted @event) => PreparationStartedAt = @event.PreparationStartedAt;

    private void Apply(OrderPrepared @event)
    {
        IsCompleted = true;
        OrderPreparedAt = @event.OrderPreparedAt;
    }

    private void Apply(OrderRemakeRequested @event)
    {
        Remake = @event.Remake;
        RemakeVersion = @event.Version;
        IsCompleted = false;
        PreparationStartedAt = null;
        OrderPreparedAt = null;
    }

    private void Apply(OrderCanceled @event) => ApplyCancel(@event.CanceledAt);

    private void Apply(OrderCanceledBeforePlaced @event)
    {
        Id = @event.Id;
        ApplyCancel(@event.CanceledAt);
    }

    private void ApplyCancel(DateTimeOffset canceledAt)
    {
        IsCanceled = true;
        CanceledAt = canceledAt;
    }
}
