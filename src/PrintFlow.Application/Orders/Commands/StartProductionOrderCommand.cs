using PrintFlow.Application.Common;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders.Commands;

/// <summary>Operator moves an Accepted order into production (spec FR-11).</summary>
public sealed class StartProductionOrderCommand(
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
            order.EnsureStartProductionAllowed();
            order.CheckVersion(expectedVersion);
        });

        OrderObservers.AttachDefault(order, orders);
        order.StartProduction(actorId);

        return await orderAppService.ToDtoAsync(order, ct);
    }
}

