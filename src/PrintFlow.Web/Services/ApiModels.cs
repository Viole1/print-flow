namespace PrintFlow.Services;

public sealed record MeDto(Guid Id, string Email, string DisplayName, IReadOnlyList<string> Roles);

public sealed record ProductSummaryDto(Guid Id, string Code, string Name, int MinQuantity, decimal SetupFee);
public sealed record MaterialDto(Guid Id, string Code, string Name);
public sealed record FormatDto(Guid Id, string Code, string Name);
public sealed record ServiceOptionDto(Guid Id, string Code, string Name, string ChargeType, decimal Price);
public sealed record ProductVariantDto(Guid Id, Guid MaterialId, Guid FormatId, string PrintMode, decimal UnitPrice, bool SupportsUrgent);

public sealed record ProductConfigurationDto(
    Guid ProductId,
    string ProductCode,
    string ProductName,
    int MinQuantity,
    decimal SetupFee,
    IReadOnlyList<MaterialDto> Materials,
    IReadOnlyList<FormatDto> Formats,
    IReadOnlyList<ProductVariantDto> Variants,
    IReadOnlyList<ServiceOptionDto> Services);

public sealed record PriceLineDto(string Code, string Description, int Quantity, decimal? UnitPrice, decimal Amount, int SortOrder);
public sealed record PreviewPricingResponse(IReadOnlyList<PriceLineDto> Lines, decimal Total, string Currency, int PricingVersion);

public sealed record DeliveryAddressDto(string Recipient, string Phone, string City, string AddressLine, string PostalCode);

public sealed record ArtworkDto(Guid Id, string OriginalName, string ContentType, long SizeBytes, DateTimeOffset CreatedAt, bool IsCurrent);

public sealed record OrderItemDto(
    Guid Id,
    Guid VariantId,
    int Quantity,
    int? FoldCount,
    IReadOnlyList<Guid> ServiceOptionIds,
    decimal Total,
    Guid? CurrentArtworkId,
    IReadOnlyList<ArtworkDto> Artworks);

public sealed record OrderDto(
    Guid Id,
    string? Number,
    string Status,
    bool IsUrgent,
    string FulfillmentMethod,
    DeliveryAddressDto? DeliveryAddress,
    string? PromoCode,
    string Currency,
    decimal Subtotal,
    decimal Discount,
    decimal UrgencyFee,
    decimal DeliveryFee,
    decimal Total,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<OrderItemDto> Items);

public sealed record OrderSummaryDto(Guid Id, string? Number, string Status, decimal Total, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record QuoteDto(
    Guid QuoteId,
    long OrderVersion,
    int PricingVersion,
    string Currency,
    IReadOnlyList<PriceLineDto> Lines,
    decimal Subtotal,
    decimal Discount,
    decimal UrgencyFee,
    decimal DeliveryFee,
    decimal Total,
    DateTimeOffset ExpiresAt);

public sealed record OrderHistoryEntryDto(
    Guid Id,
    Guid ActorId,
    string Action,
    string? FromStatus,
    string ToStatus,
    string? Comment,
    DateTimeOffset CreatedAt);

public sealed record NotificationDto(Guid Id, Guid OrderId, string Type, string Message, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public sealed record UpdateOrderPayload(
    long ExpectedVersion,
    bool? IsUrgent,
    string? FulfillmentMethod,
    DeliveryAddressDto? DeliveryAddress,
    string? PromoCode);

public sealed record UpsertItemPayload(
    long ExpectedVersion,
    Guid VariantId,
    int Quantity,
    int? FoldCount,
    IReadOnlyCollection<Guid> ServiceOptionIds);
