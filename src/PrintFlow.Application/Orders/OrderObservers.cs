using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders;

/// <summary>
/// Observer (spec section 6, pattern 11): turns every <see cref="Order"/> status-change
/// notification into a persisted audit row, in the same transaction as the mutation (NFR-03).
/// </summary>
public sealed class OrderHistoryObserver(IOrderRepository orders) : IOrderObserver
{
    public void OnOrderEvent(Order order, string action, OrderStatus? fromStatus, OrderStatus toStatus, Guid actorId, string? comment)
    {
        orders.TrackNew(new OrderHistory
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            ActorId = actorId,
            Action = action,
            FromStatus = fromStatus?.ToString(),
            ToStatus = toStatus.ToString(),
            Comment = comment,
            CreatedAt = DateTimeOffset.UtcNow
        });
    }
}

/// <summary>Observer (pattern 11): notifies the order's customer in-app of every status change.</summary>
public sealed class OrderNotificationObserver(IOrderRepository orders) : IOrderObserver
{
    public void OnOrderEvent(Order order, string action, OrderStatus? fromStatus, OrderStatus toStatus, Guid actorId, string? comment)
    {
        orders.TrackNew(new Notification
        {
            Id = Guid.NewGuid(),
            UserId = order.CustomerId,
            OrderId = order.Id,
            Type = action,
            Message = BuildMessage(order, action, comment),
            CreatedAt = DateTimeOffset.UtcNow
        });
    }

    private static string BuildMessage(Order order, string action, string? comment)
    {
        var label = order.Number ?? order.Id.ToString();
        return action switch
        {
            "Submit" => $"Order {label} was submitted.",
            "Resubmit" => $"Order {label} was resubmitted.",
            "Cancel" => $"Order {label} was cancelled.",
            "Accept" => $"Order {label} was accepted.",
            "RequestChanges" => $"Order {label} requires changes: {comment}",
            "StartProduction" => $"Order {label} is now in production.",
            "MarkReady" => $"Order {label} is ready.",
            "Complete" => $"Order {label} was completed.",
            _ => $"Order {label} status changed to {order.Status}."
        };
    }
}

/// <summary>Attaches the two default observers (history + notification) used by every command.</summary>
public static class OrderObservers
{
    public static void AttachDefault(Order order, IOrderRepository orders)
    {
        order.Subscribe(new OrderHistoryObserver(orders));
        order.Subscribe(new OrderNotificationObserver(orders));
    }
}

