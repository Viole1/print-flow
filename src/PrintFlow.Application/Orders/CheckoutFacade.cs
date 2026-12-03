using PrintFlow.Application.Catalog;
using PrintFlow.Application.Common;
using PrintFlow.Application.Configuration;
using PrintFlow.Application.Orders.Commands;
using PrintFlow.Application.Pricing;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders;

/// <summary>
/// Facade (spec section 6, pattern 6): coordinates the checkout steps — validating the draft,
/// recomputing the authoritative price breakdown, creating/consuming a time-boxed
/// <see cref="Quote"/>, and running the Submit/Resubmit/Cancel <see cref="IOrderCommand"/>s
/// (pattern 10) behind an idempotency guard (pattern 11 observers are attached inside each
/// command). Reuses <see cref="OrderAppService"/> for ownership-checked loading/DTO mapping and
/// the Builder/Template Method/Decorator/Strategy calculators (patterns 1/12/4/7) for pricing.
/// </summary>
public sealed class CheckoutFacade(
    IOrderRepository orders,
    ConfigurationAppService configurationAppService,
    OrderAppService orderAppService,
    IdempotencyGuard idempotency)
{
    private static readonly TimeSpan QuoteTtl = TimeSpan.FromMinutes(15);

    public async Task<QuoteDto> CreateQuoteAsync(Guid customerId, Guid orderId, long expectedVersion, CancellationToken ct = default)
    {
        var order = await orderAppService.GetTrackedOrderAsync(customerId, orderId, ct);
        DomainErrorMapper.Run(() =>
        {
            order.EnsureEditable();
            order.CheckVersion(expectedVersion);
        });

        if (order.Items.Count == 0)
        {
            throw ProblemException.BadRequest(ErrorCodes.EmptyOrder, "Cannot quote an order without items.");
        }

        var breakdown = await orderAppService.BuildPriceBreakdownAsync(order, ct: ct);
        var quote = Quote.Create(
            order.Id, order.Version, breakdown.PricingVersion,
            System.Text.Json.JsonSerializer.Serialize(breakdown.Result.Lines), breakdown.Result.Total, QuoteTtl);

        orders.TrackNew(quote);
        await orders.SaveChangesAsync(ct);

        return ToQuoteDto(quote, breakdown);
    }

    public Task<OrderDto> SubmitAsync(
        Guid customerId, Guid orderId, long expectedVersion, Guid quoteId, string idempotencyKey, CancellationToken ct = default) =>
        RunIdempotentAsync(
            customerId, "SubmitOrder", idempotencyKey, $"{orderId}:{quoteId}:{expectedVersion}", orderId,
            order => new SubmitOrderCommand(orders, orderAppService, configurationAppService, order, customerId, expectedVersion, quoteId).ExecuteAsync(ct),
            ct);

    public Task<OrderDto> ResubmitAsync(
        Guid customerId, Guid orderId, long expectedVersion, string idempotencyKey, CancellationToken ct = default) =>
        RunIdempotentAsync(
            customerId, "ResubmitOrder", idempotencyKey, $"{orderId}:{expectedVersion}", orderId,
            order => new ResubmitOrderCommand(orders, orderAppService, order, customerId, expectedVersion).ExecuteAsync(ct),
            ct);

    public Task<OrderDto> CancelAsync(
        Guid customerId, Guid orderId, long expectedVersion, string idempotencyKey, CancellationToken ct = default) =>
        RunIdempotentAsync(
            customerId, "CancelOrder", idempotencyKey, $"{orderId}:{expectedVersion}", orderId,
            order => new CancelOrderCommand(orders, orderAppService, order, customerId, expectedVersion).ExecuteAsync(ct),
            ct);

    /// <summary>FR-14: repeats a past order into a fresh Draft (Prototype, pattern 3; see <see cref="RepeatOrderCommand"/>).</summary>
    public Task<OrderDto> RepeatAsync(
        Guid customerId, Guid orderId, string idempotencyKey, CancellationToken ct = default) =>
        RunIdempotentAsync(
            customerId, "RepeatOrder", idempotencyKey, $"{orderId}", orderId,
            order => new RepeatOrderCommand(orders, orderAppService, configurationAppService, order, customerId).ExecuteAsync(ct),
            ct);

    private async Task<OrderDto> RunIdempotentAsync(
        Guid customerId, string operation, string idempotencyKey, string requestPayload, Guid orderId,
        Func<Order, Task<OrderDto>> runCommand, CancellationToken ct)
    {
        var requestHash = IdempotencyGuard.Hash(requestPayload);
        var replay = await idempotency.TryReplayAsync<OrderDto>(customerId, operation, idempotencyKey, requestHash, ct);
        if (replay is not null)
        {
            return replay;
        }

        var order = await orderAppService.GetTrackedOrderAsync(customerId, orderId, ct);
        var dto = await runCommand(order);

        idempotency.RecordPending(customerId, operation, idempotencyKey, requestHash, dto);
        await orders.SaveChangesAsync(ct);
        return dto;
    }

    private static QuoteDto ToQuoteDto(Quote quote, OrderBreakdown breakdown) => new(
        quote.Id,
        quote.OrderVersion,
        quote.PricingVersion,
        breakdown.Currency,
        breakdown.Result.Lines.OrderBy(l => l.SortOrder)
            .Select(l => new PriceLineDto(l.Code, l.Description, l.Quantity, l.UnitPrice, l.Amount, l.SortOrder))
            .ToArray(),
        breakdown.Result.Subtotal,
        breakdown.Result.Discount,
        breakdown.Result.UrgencyFee,
        breakdown.Result.DeliveryFee,
        breakdown.Result.Total,
        quote.ExpiresAt);
}

public sealed record ItemServiceSnapshotDto(string Code, string Name, string ChargeType, decimal Price);

public sealed record ItemConfigurationSnapshotDto(
    string ProductCode,
    string ProductName,
    Guid VariantId,
    string MaterialCode,
    string FormatCode,
    string PrintMode,
    int Quantity,
    int? FoldCount,
    IReadOnlyList<ItemServiceSnapshotDto> Services);




