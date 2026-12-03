using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace PrintFlow.Services;

public sealed class ApiException(int statusCode, string code, string message, IReadOnlyDictionary<string, string[]>? errors)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public IReadOnlyDictionary<string, string[]>? Errors { get; } = errors;

    public string Describe()
    {
        if (Errors is not { Count: > 0 })
        {
            return $"{Message} ({Code})";
        }

        var details = string.Join(" ", Errors.SelectMany(e => e.Value));
        return $"{Message} {details} ({Code})";
    }
}

/// <summary>
/// Per-circuit API client. It owns its cookie container so each browser session holds its own
/// Identity cookie issued by the API; it is scoped, so the session ends with the circuit.
/// </summary>
public sealed class ApiClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public ApiClient(IConfiguration configuration)
    {
        var handler = new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer() };
        var baseUrl = configuration["Api:BaseUrl"] ?? "http://localhost:5080";
        _http = new HttpClient(handler, disposeHandler: true) { BaseAddress = new Uri(baseUrl) };
    }

    public void Dispose() => _http.Dispose();

    // Auth
    public Task<MeDto> RegisterAsync(string email, string password, string displayName) =>
        SendAsync<MeDto>(HttpMethod.Post, "api/v1/auth/register", new { email, password, displayName });

    public Task<MeDto> LoginAsync(string email, string password) =>
        SendAsync<MeDto>(HttpMethod.Post, "api/v1/auth/login", new { email, password });

    public Task LogoutAsync() => SendAsync(HttpMethod.Post, "api/v1/auth/logout");

    public async Task<MeDto?> GetMeAsync()
    {
        try
        {
            return await SendAsync<MeDto>(HttpMethod.Get, "api/v1/auth/me");
        }
        catch (ApiException ex) when (ex.StatusCode == 401)
        {
            return null;
        }
    }

    // Catalog and pricing
    public Task<IReadOnlyList<ProductSummaryDto>> GetProductsAsync() =>
        SendAsync<IReadOnlyList<ProductSummaryDto>>(HttpMethod.Get, "api/v1/catalog/products");

    public Task<ProductConfigurationDto> GetProductConfigurationAsync(Guid productId) =>
        SendAsync<ProductConfigurationDto>(HttpMethod.Get, $"api/v1/catalog/products/{productId}/configuration");

    public Task<PreviewPricingResponse> PreviewAsync(Guid variantId, int quantity, int? foldCount, IReadOnlyCollection<Guid> serviceOptionIds) =>
        SendAsync<PreviewPricingResponse>(HttpMethod.Post, "api/v1/pricing/preview", new { variantId, quantity, foldCount, serviceOptionIds });

    // Customer orders
    public Task<OrderDto> GetOrCreateDraftAsync() => SendAsync<OrderDto>(HttpMethod.Post, "api/v1/orders/draft");

    public Task<PagedResult<OrderSummaryDto>> ListOrdersAsync(string? status, int page, int pageSize = 20) =>
        SendAsync<PagedResult<OrderSummaryDto>>(HttpMethod.Get, $"api/v1/orders?page={page}&pageSize={pageSize}{StatusQuery(status)}");

    public Task<OrderDto> GetOrderAsync(Guid orderId) => SendAsync<OrderDto>(HttpMethod.Get, $"api/v1/orders/{orderId}");

    public Task<IReadOnlyList<OrderHistoryEntryDto>> GetHistoryAsync(Guid orderId) =>
        SendAsync<IReadOnlyList<OrderHistoryEntryDto>>(HttpMethod.Get, $"api/v1/orders/{orderId}/history");

    public Task<OrderDto> UpdateOrderAsync(Guid orderId, UpdateOrderPayload payload) =>
        SendAsync<OrderDto>(HttpMethod.Patch, $"api/v1/orders/{orderId}", payload);

    public Task<OrderDto> AddItemAsync(Guid orderId, UpsertItemPayload payload) =>
        SendAsync<OrderDto>(HttpMethod.Post, $"api/v1/orders/{orderId}/items", payload);

    public Task<OrderDto> UpdateItemAsync(Guid orderId, Guid itemId, UpsertItemPayload payload) =>
        SendAsync<OrderDto>(HttpMethod.Put, $"api/v1/orders/{orderId}/items/{itemId}", payload);

    public Task DeleteItemAsync(Guid orderId, Guid itemId, long version) =>
        SendAsync(HttpMethod.Delete, $"api/v1/orders/{orderId}/items/{itemId}", headers: new() { ["X-Order-Version"] = version.ToString() });

    public async Task<OrderDto> UploadArtworkAsync(Guid orderId, Guid itemId, long version, string fileName, string contentType, Stream content)
    {
        using var form = new MultipartFormDataContent();
        var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "application/pdf" : contentType);
        form.Add(file, "file", fileName);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/orders/{orderId}/items/{itemId}/artworks") { Content = form };
        request.Headers.Add("X-Order-Version", version.ToString());
        return await ReadAsync<OrderDto>(await _http.SendAsync(request));
    }

    public Task<QuoteDto> CreateQuoteAsync(Guid orderId, long version) =>
        SendAsync<QuoteDto>(HttpMethod.Post, $"api/v1/orders/{orderId}/quote", new { expectedVersion = version });

    public Task<OrderDto> SubmitAsync(Guid orderId, Guid quoteId, long version, string idempotencyKey) =>
        SendAsync<OrderDto>(HttpMethod.Post, $"api/v1/orders/{orderId}/submit", new { quoteId, expectedVersion = version }, Idempotent(idempotencyKey));

    public Task<OrderDto> ResubmitAsync(Guid orderId, long version, string idempotencyKey) =>
        SendAsync<OrderDto>(HttpMethod.Post, $"api/v1/orders/{orderId}/resubmit", new { expectedVersion = version }, Idempotent(idempotencyKey));

    public Task<OrderDto> CancelAsync(Guid orderId, long version, string idempotencyKey) =>
        SendAsync<OrderDto>(HttpMethod.Post, $"api/v1/orders/{orderId}/cancel", new { expectedVersion = version }, Idempotent(idempotencyKey));

    public Task<OrderDto> RepeatAsync(Guid orderId, string idempotencyKey) =>
        SendAsync<OrderDto>(HttpMethod.Post, $"api/v1/orders/{orderId}/repeat", headers: Idempotent(idempotencyKey));

    public Task<DownloadedFile> DownloadArtworkAsync(Guid orderId, Guid itemId, Guid artworkId, bool asOperator) =>
        DownloadAsync(asOperator
            ? $"api/v1/operator/orders/{orderId}/items/{itemId}/artworks/{artworkId}/content"
            : $"api/v1/orders/{orderId}/items/{itemId}/artworks/{artworkId}/content");

    public Task<DownloadedFile> DownloadDocumentAsync(Guid orderId, string format, bool asOperator) =>
        DownloadAsync(asOperator
            ? $"api/v1/operator/orders/{orderId}/documents/{format}"
            : $"api/v1/orders/{orderId}/documents/{format}");

    // Notifications
    public Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync() =>
        SendAsync<IReadOnlyList<NotificationDto>>(HttpMethod.Get, "api/v1/notifications?page=1&pageSize=50");

    public Task MarkNotificationReadAsync(Guid notificationId) =>
        SendAsync(HttpMethod.Post, $"api/v1/notifications/{notificationId}/read");

    // Operator
    public Task<PagedResult<OrderSummaryDto>> ListOperatorOrdersAsync(string? status, int page, int pageSize = 20) =>
        SendAsync<PagedResult<OrderSummaryDto>>(HttpMethod.Get, $"api/v1/operator/orders?page={page}&pageSize={pageSize}{StatusQuery(status)}");

    public Task<OrderDto> GetOperatorOrderAsync(Guid orderId) =>
        SendAsync<OrderDto>(HttpMethod.Get, $"api/v1/operator/orders/{orderId}");

    public Task<IReadOnlyList<OrderHistoryEntryDto>> GetOperatorHistoryAsync(Guid orderId) =>
        SendAsync<IReadOnlyList<OrderHistoryEntryDto>>(HttpMethod.Get, $"api/v1/operator/orders/{orderId}/history");

    /// <param name="action">accept, start-production, mark-ready or complete.</param>
    public Task<OrderDto> OperatorActionAsync(Guid orderId, string action, long version, string idempotencyKey) =>
        SendAsync<OrderDto>(HttpMethod.Post, $"api/v1/operator/orders/{orderId}/{action}", new { expectedVersion = version }, Idempotent(idempotencyKey));

    public Task<OrderDto> RequestChangesAsync(Guid orderId, long version, string comment, string idempotencyKey) =>
        SendAsync<OrderDto>(HttpMethod.Post, $"api/v1/operator/orders/{orderId}/request-changes", new { expectedVersion = version, comment }, Idempotent(idempotencyKey));

    private static string StatusQuery(string? status) =>
        string.IsNullOrWhiteSpace(status) ? "" : $"&status={Uri.EscapeDataString(status)}";

    private static Dictionary<string, string> Idempotent(string key) => new() { ["Idempotency-Key"] = key };

    private async Task<DownloadedFile> DownloadAsync(string url)
    {
        using var response = await _http.GetAsync(url);
        if (!response.IsSuccessStatusCode)
        {
            throw await ToExceptionAsync(response);
        }

        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"') ?? "download";
        return new DownloadedFile(fileName, await response.Content.ReadAsByteArrayAsync());
    }

    private Task SendAsync(HttpMethod method, string url, object? body = null, Dictionary<string, string>? headers = null) =>
        SendCoreAsync(method, url, body, headers);

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null, Dictionary<string, string>? headers = null)
    {
        using var response = await SendRawAsync(method, url, body, headers);
        return await ReadAsync<T>(response);
    }

    private async Task SendCoreAsync(HttpMethod method, string url, object? body, Dictionary<string, string>? headers)
    {
        using var response = await SendRawAsync(method, url, body, headers);
        if (!response.IsSuccessStatusCode)
        {
            throw await ToExceptionAsync(response);
        }
    }

    private Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string url, object? body, Dictionary<string, string>? headers)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.Add(name, value);
            }
        }

        return _http.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await ToExceptionAsync(response);
        }

        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<ApiException> ToExceptionAsync(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        try
        {
            var text = await response.Content.ReadAsStringAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                var code = root.TryGetProperty("code", out var c) ? c.GetString() : null;
                var title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
                Dictionary<string, string[]>? errors = null;
                if (root.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
                {
                    errors = e.EnumerateObject().ToDictionary(
                        p => p.Name,
                        p => p.Value.ValueKind == JsonValueKind.Array
                            ? p.Value.EnumerateArray().Select(v => v.GetString() ?? "").ToArray()
                            : []);
                }

                return new ApiException(status, code ?? $"HTTP_{status}", title ?? response.ReasonPhrase ?? "Request failed.", errors);
            }
        }
        catch (JsonException)
        {
            // Fall through to the generic error below.
        }

        return new ApiException(status, $"HTTP_{status}", response.ReasonPhrase ?? "Request failed.", null);
    }
}

public sealed record DownloadedFile(string FileName, byte[] Content);
