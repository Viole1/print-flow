using PrintFlow.Application.Common;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders.Commands;

/// <summary>Resubmission after an operator requested changes (spec FR-12): no re-pricing, just artwork + status.</summary>
public sealed class ResubmitOrderCommand(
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
            order.EnsureResubmittable();
            order.CheckVersion(expectedVersion);
            order.EnsureArtworksComplete();
        });

        OrderObservers.AttachDefault(order, orders);
        order.Resubmit(actorId);

        return await orderAppService.ToDtoAsync(order, ct);
    }
}

