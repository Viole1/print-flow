using PrintFlow.Application.Common;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders.Commands;

/// <summary>Cancellation by the customer (spec FR-09): Draft/Submitted/RequiresChanges -&gt; Cancelled.</summary>
public sealed class CancelOrderCommand(
    IOrderRepository orders,
    OrderAppService orderAppService,
    Order order,
    Guid actorId,
    long expectedVersion) : IOrderCommand
{
    public async Task<OrderDto> ExecuteAsync(CancellationToken ct = default)
    {
        DomainErrorMapper.Run(() =>
        {
            order.EnsureCancellable();
            order.CheckVersion(expectedVersion);
        });

        OrderObservers.AttachDefault(order, orders);
        order.MarkCancelled(actorId);

        return await orderAppService.ToDtoAsync(order, ct);
    }
}

