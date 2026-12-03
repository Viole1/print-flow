namespace PrintFlow.Application.Pricing;

public sealed record PriceLineDto(
    string Code,
    string Description,
    int Quantity,
    decimal? UnitPrice,
    decimal Amount,
    int SortOrder);

public sealed record PreviewPricingResponse(
    IReadOnlyList<PriceLineDto> Lines,
    decimal Total,
    string Currency,
    int PricingVersion);

