using System.Text.Json;
using PrintFlow.Application.Catalog;
using PrintFlow.Application.Common;
using PrintFlow.Application.Configuration;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders.Commands;

/// <summary>
/// First submission of a Draft order (spec FR-07): validates the quote, fixes configuration/price
/// snapshots on every item, assigns the order number, and persists the price-line breakdown.
/// </summary>
public sealed class SubmitOrderCommand(
    IOrderRepository orders,
    OrderAppService orderAppService,
    ConfigurationAppService configurationAppService,
    Order order,
    Guid actorId,
    long expectedVersion,
    Guid quoteId) : IOrderCommand
{
    public async Task<OrderDto> ExecuteAsync(CancellationToken ct = default)
    {
        DomainErrorMapper.Run(() =>
        {
            order.EnsureSubmittable();
            order.CheckVersion(expectedVersion);
        });

        if (order.Items.Count == 0)
        {
            throw ProblemException.BadRequest(ErrorCodes.EmptyOrder, "Cannot submit an order without items.");
        }

        var breakdown = await orderAppService.BuildPriceBreakdownAsync(order, requireArtwork: true, ct: ct);

        var quote = await orders.GetQuoteAsync(order.Id, quoteId, ct)
            ?? throw ProblemException.NotFound("NOT_FOUND", "Quote not found.");

        var now = DateTimeOffset.UtcNow;
        if (quote.IsExpired(now))
        {
            throw ProblemException.Conflict(ErrorCodes.QuoteExpired, "The quote has expired; create a new one.");
        }
        if (quote.OrderVersion != order.Version)
        {
            throw ProblemException.Conflict(ErrorCodes.OrderVersionConflict, "The order changed after the quote was created; create a new quote.");
        }

        if (breakdown.PricingVersion != quote.PricingVersion || breakdown.Result.Total != quote.Total)
        {
            throw ProblemException.Conflict(ErrorCodes.PriceChanged, "Pricing changed after the quote was created; create a new quote.");
        }

        foreach (var item in order.Items)
        {
            var built = await configurationAppService.BuildAsync(
                new BuildConfigurationRequest(item.VariantId, item.Quantity, item.FoldCount, item.Services.Select(s => s.ServiceOptionId).ToArray()), ct);

            var snapshot = new ItemConfigurationSnapshotDto(
                built.Product.Code.ToString(),
                built.Product.Name,
                built.Variant.Id,
                built.Variant.Material!.Code.ToString(),
                built.Variant.Format!.Code.ToString(),
                built.Variant.PrintMode.ToString(),
                item.Quantity,
                item.FoldCount,
                built.SelectedServices.Select(s => new ItemServiceSnapshotDto(s.Code.ToString(), s.Name, s.ChargeType.ToString(), s.Price)).ToArray());

            item.Snapshot(JsonSerializer.Serialize(snapshot), built.Variant.UnitPrice, built.Product.SetupFee);
        }

        var number = await orders.NextOrderNumberAsync(ct);
        order.Subtotal = breakdown.Result.Subtotal;
        order.DiscountAmount = breakdown.Result.Discount;
        order.UrgencyFee = breakdown.Result.UrgencyFee;
        order.DeliveryFee = breakdown.Result.DeliveryFee;
        order.Total = breakdown.Result.Total;
        order.PricingVersion = breakdown.PricingVersion;

        OrderObservers.AttachDefault(order, orders);
        order.MarkSubmitted(number, actorId);

        foreach (var line in breakdown.Result.Lines)
        {
            orders.TrackNew(new OrderPriceLine
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                OrderItemId = null,
                Code = line.Code,
                Description = line.Description,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = line.Amount,
                SortOrder = line.SortOrder
            });
        }

        return await orderAppService.ToDtoAsync(order, ct);
    }
}

