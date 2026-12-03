using System.Security.Cryptography;
using PrintFlow.Application.Catalog;
using PrintFlow.Application.Common;
using PrintFlow.Application.Configuration;
using PrintFlow.Domain.Catalog;
using PrintFlow.Domain.Common;
using PrintFlow.Domain.Orders;
using PrintFlow.Domain.Pricing;

namespace PrintFlow.Application.Orders;

/// <summary>
/// Draft order editing use cases (spec section 12, stage 4): get-or-create draft, item CRUD,
/// artwork upload/download, all protected by the explicit optimistic-concurrency token
/// (<see cref="Domain.Orders.Order.Version"/>, spec section 7). Reuses the Builder (pattern 1)
/// via <see cref="ConfigurationAppService"/> and the Template Method/Decorator/Strategy
/// calculators (patterns 12/4/7) for the draft's display price; no new patterns in this stage.
/// </summary>
public sealed class OrderAppService(
    IOrderRepository orders,
    IArtworkStorage artworkStorage,
    ICatalogRepository catalogRepository,
    ConfigurationAppService configurationAppService)
{
    public async Task<OrderDto> GetOrCreateDraftAsync(Guid customerId, CancellationToken ct = default)
    {
        var order = await orders.GetActiveDraftAsync(customerId, ct);
        if (order is null)
        {
            order = Order.CreateDraft(customerId);
            await orders.AddAsync(order, ct);
            await orders.SaveChangesAsync(ct);
        }

        return await ToDtoAsync(order, ct);
    }

    public async Task<OrderDto> GetOrderAsync(Guid customerId, Guid orderId, CancellationToken ct = default)
    {
        var order = await LoadOwnedAsync(customerId, orderId, ct);
        return await ToDtoAsync(order, ct);
    }

    public async Task<IReadOnlyList<OrderHistoryEntryDto>> GetHistoryAsync(Guid customerId, Guid orderId, CancellationToken ct = default)
    {
        await LoadOwnedAsync(customerId, orderId, ct);
        var history = await orders.ListHistoryAsync(orderId, ct);
        return history.Select(ToHistoryDto).ToArray();
    }

    /// <summary>
    /// Loads the tracked, ownership-checked <see cref="Order"/> entity for checkout operations
    /// (spec section 12, stage 5) that mutate it beyond what <see cref="OrderAppService"/> itself exposes.
    /// </summary>
    public Task<Order> GetTrackedOrderAsync(Guid customerId, Guid orderId, CancellationToken ct = default) =>
        LoadOwnedAsync(customerId, orderId, ct);

    public async Task<PagedResult<OrderSummaryDto>> ListOrdersAsync(
        Guid customerId, string? status, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        OrderStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status, true, out var s))
            {
                throw ProblemException.BadRequest("INVALID_REQUEST", $"Unknown order status '{status}'.");
            }
            parsedStatus = s;
        }

        var (items, total) = await orders.ListByCustomerAsync(customerId, parsedStatus, page, pageSize, ct);
        var dtos = items
            .Select(o => new OrderSummaryDto(o.Id, o.Number, o.Status.ToString(), o.Total, o.CreatedAt, o.UpdatedAt))
            .ToArray();

        return new PagedResult<OrderSummaryDto>(dtos, page, pageSize, total);
    }

    public async Task<OrderDto> UpdateOrderAsync(
        Guid customerId, Guid orderId, long expectedVersion, UpdateOrderRequest request, CancellationToken ct = default)
    {
        var order = await LoadOwnedAsync(customerId, orderId, ct);
        RunDomain(() =>
        {
            order.EnsureEditable();
            order.CheckVersion(expectedVersion);
        });

        if (request.IsUrgent.HasValue)
        {
            order.IsUrgent = request.IsUrgent.Value;
            if (order.IsUrgent)
            {
                await EnsureItemsSupportUrgencyAsync(order, ct);
            }
        }

        if (request.FulfillmentMethod is not null)
        {
            if (!Enum.TryParse<FulfillmentMethod>(request.FulfillmentMethod, true, out var fulfillment))
            {
                throw ProblemException.BadRequest(DomainErrorCodes.InvalidConfiguration, "Unknown fulfillment method.");
            }
            order.FulfillmentMethod = fulfillment;
        }

        if (order.FulfillmentMethod == FulfillmentMethod.Delivery)
        {
            var address = request.DeliveryAddress ?? ToAddressDto(order.DeliveryAddress);
            if (address is null
                || string.IsNullOrWhiteSpace(address.Recipient)
                || string.IsNullOrWhiteSpace(address.Phone)
                || string.IsNullOrWhiteSpace(address.City)
                || string.IsNullOrWhiteSpace(address.AddressLine)
                || string.IsNullOrWhiteSpace(address.PostalCode))
            {
                throw ProblemException.BadRequest(DomainErrorCodes.InvalidConfiguration, "A complete delivery address is required for delivery.");
            }

            order.DeliveryAddress = new DeliveryAddress
            {
                Recipient = address.Recipient,
                Phone = address.Phone,
                City = address.City,
                AddressLine = address.AddressLine,
                PostalCode = address.PostalCode
            };
        }
        else
        {
            order.DeliveryAddress = null;
        }

        if (request.PromoCode is not null)
        {
            order.PromoCode = string.IsNullOrWhiteSpace(request.PromoCode) ? null : request.PromoCode.Trim();
        }

        order.Touch();
        await RecalculateAsync(order, ct);
        await orders.SaveChangesAsync(ct);
        return await ToDtoAsync(order, ct);
    }

    public async Task<OrderDto> AddItemAsync(
        Guid customerId, Guid orderId, long expectedVersion, UpsertOrderItemRequest request, CancellationToken ct = default)
    {
        var order = await LoadOwnedAsync(customerId, orderId, ct);
        RunDomain(() =>
        {
            order.EnsureEditable();
            order.CheckVersion(expectedVersion);
        });

        var built = await configurationAppService.BuildAsync(
            new BuildConfigurationRequest(request.VariantId, request.Quantity, request.FoldCount, request.ServiceOptionIds, order.IsUrgent), ct);

        var item = new OrderItem
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            VariantId = request.VariantId,
            Quantity = request.Quantity,
            FoldCount = request.FoldCount,
            Services = request.ServiceOptionIds.Select(id => new OrderItemService { Id = Guid.NewGuid(), ServiceOptionId = id }).ToList()
        };
        ApplyItemPrice(item, built);

        order.Items.Add(item);
        orders.TrackNew(item);
        order.Touch();
        await RecalculateAsync(order, ct);
        await orders.SaveChangesAsync(ct);
        return await ToDtoAsync(order, ct);
    }

    public async Task<OrderDto> UpdateItemAsync(
        Guid customerId, Guid orderId, Guid itemId, long expectedVersion, UpsertOrderItemRequest request, CancellationToken ct = default)
    {
        var order = await LoadOwnedAsync(customerId, orderId, ct);
        var item = order.Items.FirstOrDefault(i => i.Id == itemId)
            ?? throw ProblemException.NotFound("NOT_FOUND", "Order item not found.");

        RunDomain(() =>
        {
            order.EnsureEditable();
            order.CheckVersion(expectedVersion);
        });

        var built = await configurationAppService.BuildAsync(
            new BuildConfigurationRequest(request.VariantId, request.Quantity, request.FoldCount, request.ServiceOptionIds, order.IsUrgent), ct);

        item.VariantId = request.VariantId;
        item.Quantity = request.Quantity;
        item.FoldCount = request.FoldCount;
        item.Services.Clear();
        var newServices = request.ServiceOptionIds.Select(id => new OrderItemService { Id = Guid.NewGuid(), ServiceOptionId = id }).ToList();
        item.Services.AddRange(newServices);
        foreach (var service in newServices)
        {
            orders.TrackNew(service);
        }
        ApplyItemPrice(item, built);

        order.Touch();
        await RecalculateAsync(order, ct);
        await orders.SaveChangesAsync(ct);
        return await ToDtoAsync(order, ct);
    }

    public async Task DeleteItemAsync(
        Guid customerId, Guid orderId, Guid itemId, long expectedVersion, CancellationToken ct = default)
    {
        var order = await LoadOwnedAsync(customerId, orderId, ct);
        var item = order.Items.FirstOrDefault(i => i.Id == itemId)
            ?? throw ProblemException.NotFound("NOT_FOUND", "Order item not found.");

        RunDomain(() =>
        {
            order.EnsureEditable();
            order.CheckVersion(expectedVersion);
        });

        var storageKeys = item.Artworks.Select(a => a.StorageKey).ToArray();

        // Break the OrderItem <-> Artwork circular FK (CurrentArtworkId) in its own save,
        // otherwise EF Core cannot determine a delete order for the two tables in one batch.
        if (item.CurrentArtworkId is not null)
        {
            item.CurrentArtworkId = null;
            await orders.SaveChangesAsync(ct);
        }

        order.Items.Remove(item);
        order.Touch();
        await RecalculateAsync(order, ct);
        await orders.SaveChangesAsync(ct);

        foreach (var key in storageKeys)
        {
            await artworkStorage.DeleteAsync(key, ct);
        }
    }

    public async Task<OrderDto> UploadArtworkAsync(
        Guid customerId, Guid orderId, Guid itemId, long expectedVersion,
        string originalName, string? contentType, Stream content, CancellationToken ct = default)
    {
        var order = await LoadOwnedAsync(customerId, orderId, ct);
        var item = order.Items.FirstOrDefault(i => i.Id == itemId)
            ?? throw ProblemException.NotFound("NOT_FOUND", "Order item not found.");

        RunDomain(() =>
        {
            order.EnsureArtworkReplaceable();
            order.CheckVersion(expectedVersion);
        });

        if (!ArtworkValidation.HasPdfExtension(originalName))
        {
            throw new ProblemException(415, "UNSUPPORTED_FILE_TYPE", "Only .pdf files are accepted.");
        }
        if (!ArtworkValidation.HasPdfContentType(contentType))
        {
            throw new ProblemException(415, "UNSUPPORTED_FILE_TYPE", "Only application/pdf content is accepted.");
        }
        if (content.Length > ArtworkValidation.MaxSizeBytes)
        {
            throw new ProblemException(413, "FILE_TOO_LARGE", "Artwork must not exceed 10 MiB.");
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();

        if (!ArtworkValidation.HasPdfSignature(bytes.AsSpan(0, Math.Min(bytes.Length, 16))))
        {
            throw new ProblemException(415, "UNSUPPORTED_FILE_TYPE", "The file is not a valid PDF.");
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        buffer.Position = 0;
        var storageKey = await artworkStorage.SaveAsync(buffer, ct);

        try
        {
            var artwork = new Artwork
            {
                Id = Guid.NewGuid(),
                OrderItemId = item.Id,
                UploadedBy = customerId,
                OriginalName = Path.GetFileName(originalName),
                StorageKey = storageKey,
                ContentType = contentType ?? "application/pdf",
                SizeBytes = bytes.LongLength,
                Sha256 = sha256,
                CreatedAt = DateTimeOffset.UtcNow
            };

            item.Artworks.Add(artwork);
            orders.TrackNew(artwork);
            item.CurrentArtworkId = artwork.Id;
            order.Touch();
            await orders.SaveChangesAsync(ct);
        }
        catch
        {
            // NFR-08: never leave an orphaned storage reference if the DB write fails.
            await artworkStorage.DeleteAsync(storageKey, ct);
            throw;
        }

        return await ToDtoAsync(order, ct);
    }

    public async Task<(Stream Content, string ContentType, string FileName)> GetArtworkContentAsync(
        Guid customerId, Guid orderId, Guid itemId, Guid artworkId, CancellationToken ct = default)
    {
        var order = await LoadOwnedAsync(customerId, orderId, ct);
        return await OpenArtworkAsync(order, itemId, artworkId, ct);
    }

    /// <summary>Operator access (FR-10): any submitted (non-Draft) order's artwork.</summary>
    public async Task<(Stream Content, string ContentType, string FileName)> GetArtworkContentForOperatorAsync(
        Guid orderId, Guid itemId, Guid artworkId, CancellationToken ct = default)
    {
        var order = await orders.GetByIdAsync(orderId, ct);
        if (order is null || order.Status == OrderStatus.Draft)
        {
            throw ProblemException.NotFound("NOT_FOUND", "Order not found.");
        }
        return await OpenArtworkAsync(order, itemId, artworkId, ct);
    }

    private async Task<(Stream Content, string ContentType, string FileName)> OpenArtworkAsync(
        Order order, Guid itemId, Guid artworkId, CancellationToken ct)
    {
        var item = order.Items.FirstOrDefault(i => i.Id == itemId)
            ?? throw ProblemException.NotFound("NOT_FOUND", "Order item not found.");
        var artwork = item.Artworks.FirstOrDefault(a => a.Id == artworkId)
            ?? throw ProblemException.NotFound("NOT_FOUND", "Artwork not found.");

        var stream = await artworkStorage.OpenReadAsync(artwork.StorageKey, ct);
        return (stream, artwork.ContentType, artwork.OriginalName);
    }

    private async Task EnsureItemsSupportUrgencyAsync(Order order, CancellationToken ct)
    {
        foreach (var item in order.Items)
        {
            await configurationAppService.BuildAsync(
                new BuildConfigurationRequest(item.VariantId, item.Quantity, item.FoldCount, item.Services.Select(s => s.ServiceOptionId).ToArray(), IsUrgent: true), ct);
        }
    }

    private static void ApplyItemPrice(OrderItem item, ConfigurationBuildResult built)
    {
        var calculator = ItemPriceCalculatorFactory.Create(built.Product, built.Variant, built.Configuration, built.SelectedServices);
        item.Total = calculator.Calculate().Total;
    }

    internal async Task RecalculateAsync(Order order, CancellationToken ct)
    {
        var settings = await catalogRepository.GetActivePricingSettingsAsync(ct);
        order.Currency = settings.Currency;

        var subtotal = MoneyMath.Round(order.Items.Sum(i => i.Total));
        var discount = 0m;
        if (!string.IsNullOrWhiteSpace(order.PromoCode))
        {
            var promo = await catalogRepository.GetActivePromoCodeAsync(order.PromoCode, ct);
            var now = DateTimeOffset.UtcNow;
            var volume = subtotal >= settings.VolumeThreshold ? MoneyMath.Round(subtotal * settings.VolumeDiscountRate) : 0m;
            var promoDiscount = promo is not null && now >= promo.ValidFrom && now <= promo.ValidTo && subtotal >= promo.MinSubtotal
                ? MoneyMath.Round(subtotal * promo.DiscountRate)
                : 0m;
            discount = promoDiscount > volume ? promoDiscount : volume;
        }
        else if (subtotal >= settings.VolumeThreshold)
        {
            discount = MoneyMath.Round(subtotal * settings.VolumeDiscountRate);
        }

        var afterDiscount = MoneyMath.Round(subtotal - discount);
        var urgencyFee = order.IsUrgent ? MoneyMath.Round(afterDiscount * settings.UrgencyRate) : 0m;
        var deliveryFee = order.FulfillmentMethod == FulfillmentMethod.Delivery ? MoneyMath.Round(settings.DeliveryFee) : 0m;

        order.Subtotal = subtotal;
        order.DiscountAmount = discount;
        order.UrgencyFee = urgencyFee;
        order.DeliveryFee = deliveryFee;
        order.Total = MoneyMath.Round(afterDiscount + urgencyFee + deliveryFee);
        order.PricingVersion = settings.Version;
    }

    private async Task<Order> LoadOwnedAsync(Guid customerId, Guid orderId, CancellationToken ct)
    {
        var order = await orders.GetByIdAsync(orderId, ct);
        if (order is null || order.CustomerId != customerId)
        {
            throw ProblemException.NotFound("NOT_FOUND", "Order not found.");
        }
        return order;
    }

    private static DeliveryAddressDto? ToAddressDto(DeliveryAddress? address) =>
        address is null ? null : new DeliveryAddressDto(address.Recipient, address.Phone, address.City, address.AddressLine, address.PostalCode);

    internal static OrderHistoryEntryDto ToHistoryDto(OrderHistory h) =>
        new(h.Id, h.ActorId, h.Action, h.FromStatus, h.ToStatus, h.Comment, h.CreatedAt);

    /// <summary>
    /// Recomputes the full itemized breakdown (spec section 4) from the live catalog by
    /// re-running the same Builder + Template Method/Decorator/Strategy calculators used for
    /// item/draft pricing. Used by <see cref="CheckoutFacade"/> for both quote creation and the
    /// submit-time "did pricing change since the quote" check.
    /// </summary>
    public async Task<OrderBreakdown> BuildPriceBreakdownAsync(Order order, bool requireArtwork = false, CancellationToken ct = default)
    {
        var settings = await catalogRepository.GetActivePricingSettingsAsync(ct);

        var itemResults = new List<ItemPriceResult>();
        foreach (var item in order.Items)
        {
            var built = await configurationAppService.BuildAsync(
                new BuildConfigurationRequest(
                    item.VariantId, item.Quantity, item.FoldCount, item.Services.Select(s => s.ServiceOptionId).ToArray(),
                    order.IsUrgent, requireArtwork ? item.CurrentArtworkId is not null : null), ct);
            var calculator = ItemPriceCalculatorFactory.Create(built.Product, built.Variant, built.Configuration, built.SelectedServices);
            itemResults.Add(calculator.Calculate());
        }

        PromoCode? promo = null;
        if (!string.IsNullOrWhiteSpace(order.PromoCode))
        {
            promo = await catalogRepository.GetActivePromoCodeAsync(order.PromoCode, ct);
        }

        var result = new OrderPriceCalculator().Calculate(
            itemResults, settings, order.IsUrgent, order.FulfillmentMethod == FulfillmentMethod.Delivery, promo);

        return new OrderBreakdown(result, settings.Version, settings.Currency);
    }

    public async Task<OrderDto> ToDtoAsync(Order order, CancellationToken ct = default)
    {
        _ = ct;
        var items = order.Items
            .Select(i => new OrderItemDto(
                i.Id,
                i.VariantId,
                i.Quantity,
                i.FoldCount,
                i.Services.Select(s => s.ServiceOptionId).ToArray(),
                i.Total,
                i.CurrentArtworkId,
                i.Artworks
                    .Select(a => new ArtworkDto(a.Id, a.OriginalName, a.ContentType, a.SizeBytes, a.CreatedAt, a.Id == i.CurrentArtworkId))
                    .ToArray()))
            .ToArray();

        return new OrderDto(
            order.Id,
            order.Number,
            order.Status.ToString(),
            order.IsUrgent,
            order.FulfillmentMethod.ToString(),
            ToAddressDto(order.DeliveryAddress),
            order.PromoCode,
            order.Currency,
            order.Subtotal,
            order.DiscountAmount,
            order.UrgencyFee,
            order.DeliveryFee,
            order.Total,
            order.Version,
            order.CreatedAt,
            order.UpdatedAt,
            items);
    }

    private static void RunDomain(Action action) => DomainErrorMapper.Run(action);
}
