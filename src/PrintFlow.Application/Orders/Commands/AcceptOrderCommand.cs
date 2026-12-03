using PrintFlow.Application.Common;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders.Commands;

/// <summary>Operator accepts a Submitted order (spec FR-10); requires every item to have an artwork.</summary>
public sealed class AcceptOrderCommand(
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
            order.EnsureAcceptable();
            order.CheckVersion(expectedVersion);
            order.EnsureArtworksComplete();
        });

        OrderObservers.AttachDefault(order, orders);
        order.Accept(actorId);

        return await orderAppService.ToDtoAsync(order, ct);
    }
}

