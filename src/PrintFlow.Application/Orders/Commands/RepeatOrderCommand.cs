using PrintFlow.Application.Catalog;
using PrintFlow.Application.Common;
using PrintFlow.Application.Configuration;
using PrintFlow.Domain.Orders;
using PrintFlow.Domain.Pricing;

namespace PrintFlow.Application.Orders.Commands;

/// <summary>
/// `POST /orders/{id}/repeat` (FR-14): clones a past order's item configurations into a new
/// Draft via <see cref="Order.CreateRepeatDraft"/> (Prototype, pattern 3) — no prices, artworks,
/// history or ids are carried over. Fails with <see cref="ErrorCodes.ActiveDraftExists"/> if the
/// customer already has an active draft (spec: "один активный черновик на пользователя").
/// </summary>
public sealed class RepeatOrderCommand(
    IOrderRepository orders,
    OrderAppService orderAppService,
    ConfigurationAppService configurationAppService,
    Order source,
    Guid customerId) : IOrderCommand
{
    public async Task<OrderDto> ExecuteAsync(CancellationToken ct = default)
    {
        var existingDraft = await orders.GetActiveDraftAsync(customerId, ct);
        if (existingDraft is not null)
        {
            throw ProblemException.Conflict(ErrorCodes.ActiveDraftExists, "An active draft already exists.");
        }

        var draft = Order.CreateRepeatDraft(source, customerId);
        await orders.AddAsync(draft, ct);

        // Display price is recomputed from the live catalog, never copied from the source order.
        foreach (var item in draft.Items)
        {
            var built = await configurationAppService.BuildAsync(
                new BuildConfigurationRequest(item.VariantId, item.Quantity, item.FoldCount, item.Services.Select(s => s.ServiceOptionId).ToArray()), ct);
            item.Total = ItemPriceCalculatorFactory.Create(built.Product, built.Variant, built.Configuration, built.SelectedServices).Calculate().Total;
        }

        await orderAppService.RecalculateAsync(draft, ct);
        await orders.SaveChangesAsync(ct);

        return await orderAppService.ToDtoAsync(draft, ct);
    }
}
