using PrintFlow.Application.Common;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders.Commands;

/// <summary>Operator marks an in-production order as ready for pickup/delivery (spec FR-11).</summary>
public sealed class MarkReadyOrderCommand(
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
            order.EnsureMarkReadyAllowed();
            order.CheckVersion(expectedVersion);
        });

        OrderObservers.AttachDefault(order, orders);
        order.MarkReady(actorId);

        return await orderAppService.ToDtoAsync(order, ct);
    }
}

