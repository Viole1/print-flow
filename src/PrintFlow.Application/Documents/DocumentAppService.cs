using System.Text.Json;
using PrintFlow.Application.Common;
using PrintFlow.Application.Orders;
using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Documents;

/// <summary>
/// Application service backing `GET /orders/{orderId}/documents/{format}` (FR-13): builds the
/// renderer-agnostic model from the order's fixed snapshots and dispatches to the right
/// <see cref="DocumentExportService"/> (Factory Method, pattern 2), caching the rendered bytes
/// by (order, format, template version) in `order_documents`/<see cref="IDocumentStorage"/>.
/// </summary>
public sealed class DocumentAppService(
    IOrderRepository orders,
    IDocumentStorage documentStorage,
    HtmlDocumentExportService htmlExportService,
    PdfDocumentExportService pdfExportService,
    TextDocumentExportService textExportService)
{
    private const int TemplateVersion = 1;

    /// <param name="customerId">Owner of the order; null for operator access to any submitted order.</param>
    public async Task<(Stream Content, string ContentType, string FileName)> GetOrCreateDocumentAsync(
        Guid? customerId, Guid orderId, string format, CancellationToken ct = default)
    {
        if (!Enum.TryParse<DocumentFormat>(format.Equals("txt", StringComparison.OrdinalIgnoreCase) ? "Text" : format, true, out var docFormat))
        {
            throw ProblemException.BadRequest("INVALID_REQUEST", "Format must be 'html', 'pdf' or 'txt'.");
        }

        var order = await orders.GetByIdAsync(orderId, ct);
        if (order is null || (customerId is not null && order.CustomerId != customerId))
        {
            throw ProblemException.NotFound("NOT_FOUND", "Order not found.");
        }

        if (order.Number is null)
        {
            throw ProblemException.BadRequest(
                "DOCUMENT_NOT_AVAILABLE", "The order confirmation document is only available after submission.");
        }

        var (contentType, extension) = docFormat switch
        {
            DocumentFormat.Pdf => ("application/pdf", "pdf"),
            DocumentFormat.Text => ("text/plain; charset=utf-8", "txt"),
            _ => ("text/html; charset=utf-8", "html")
        };
        var fileName = $"{order.Number}.{extension}";

        var existing = await orders.GetDocumentAsync(orderId, docFormat, TemplateVersion, ct);
        if (existing is not null)
        {
            return (await documentStorage.OpenReadAsync(existing.StorageKey, ct), contentType, fileName);
        }

        var model = BuildModel(order);

        var requiredFields = new RequiredFieldsVisitor();
        DocumentTreeBuilder.Build(model).Accept(requiredFields);
        if (requiredFields.MissingFields.Count > 0)
        {
            throw ProblemException.Conflict(
                "DOCUMENT_INCOMPLETE", $"Missing required fields: {string.Join(", ", requiredFields.MissingFields)}.");
        }

        DocumentExportService exportService = docFormat switch
        {
            DocumentFormat.Pdf => pdfExportService,
            DocumentFormat.Text => textExportService,
            _ => htmlExportService
        };
        var rendered = await exportService.ExportAsync(model, ct);

        var storageKey = await documentStorage.SaveAsync(rendered.Bytes, rendered.FileExtension, ct);
        orders.TrackNew(new OrderDocument
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            Format = docFormat,
            TemplateVersion = TemplateVersion,
            StorageKey = storageKey,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await orders.SaveChangesAsync(ct);

        return (new MemoryStream(rendered.Bytes), rendered.ContentType, fileName);
    }

    private static OrderDocumentModel BuildModel(Order order)
    {
        var items = order.Items.Select(item =>
        {
            var snapshot = item.ConfigurationSnapshotJson is null
                ? null
                : JsonSerializer.Deserialize<ItemConfigurationSnapshotDto>(item.ConfigurationSnapshotJson);

            return new OrderDocumentItemModel(
                snapshot?.ProductName ?? "",
                snapshot?.MaterialCode ?? "",
                snapshot?.FormatCode ?? "",
                snapshot?.PrintMode ?? "",
                item.Quantity,
                item.FoldCount,
                snapshot?.Services.Select(s => s.Name).ToArray() ?? [],
                item.Total);
        }).ToArray();

        return new OrderDocumentModel(
            order.Number ?? "",
            order.Status.ToString(),
            order.SubmittedAt,
            order.Currency,
            items,
            order.Subtotal,
            order.DiscountAmount,
            order.UrgencyFee,
            order.DeliveryFee,
            order.Total);
    }
}

