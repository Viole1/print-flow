using System.Globalization;
using Microsoft.JSInterop;

namespace PrintFlow.Services;

public sealed class AuthState(ApiClient api)
{
    private bool _loaded;

    public MeDto? User { get; private set; }
    public bool IsCustomer => User?.Roles.Contains("Customer") == true;
    public bool IsOperator => User?.Roles.Contains("Operator") == true;

    public event Action? Changed;

    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }

        User = await api.GetMeAsync();
        _loaded = true;
    }

    public async Task LoginAsync(string email, string password) => Set(await api.LoginAsync(email, password));

    public async Task RegisterAsync(string email, string password, string displayName) =>
        Set(await api.RegisterAsync(email, password, displayName));

    public async Task LogoutAsync()
    {
        await api.LogoutAsync();
        Set(null);
    }

    private void Set(MeDto? user)
    {
        User = user;
        _loaded = true;
        Changed?.Invoke();
    }
}

/// <summary>Resolves catalog ids (variants, services) to display names for order screens.</summary>
public sealed class CatalogLookup(ApiClient api)
{
    private IReadOnlyList<ProductConfigurationDto>? _configurations;

    public async Task<IReadOnlyList<ProductConfigurationDto>> GetAllAsync()
    {
        if (_configurations is null)
        {
            var products = await api.GetProductsAsync();
            var list = new List<ProductConfigurationDto>();
            foreach (var product in products)
            {
                list.Add(await api.GetProductConfigurationAsync(product.Id));
            }

            _configurations = list;
        }

        return _configurations;
    }

    public ProductConfigurationDto? FindProductByVariant(Guid variantId) =>
        _configurations?.FirstOrDefault(c => c.Variants.Any(v => v.Id == variantId));

    public string VariantLabel(Guid variantId)
    {
        var product = FindProductByVariant(variantId);
        var variant = product?.Variants.First(v => v.Id == variantId);
        if (product is null || variant is null)
        {
            return variantId.ToString();
        }

        var material = product.Materials.FirstOrDefault(m => m.Id == variant.MaterialId)?.Name;
        var format = product.Formats.FirstOrDefault(f => f.Id == variant.FormatId)?.Name;
        return $"{product.ProductName} · {material} · {format} · {variant.PrintMode}";
    }

    public string ServiceName(Guid serviceId) =>
        _configurations?.SelectMany(c => c.Services).FirstOrDefault(s => s.Id == serviceId)?.Name ?? serviceId.ToString();
}

public sealed class FileDownloader(IJSRuntime js)
{
    public async Task SaveAsync(DownloadedFile file)
    {
        using var stream = new MemoryStream(file.Content);
        using var reference = new DotNetStreamReference(stream);
        await js.InvokeVoidAsync("printflowDownload", file.FileName, reference);
    }
}

public static class Fmt
{
    public static string Money(decimal amount, string currency = "EUR") =>
        $"{amount.ToString("0.00", CultureInfo.InvariantCulture)} {currency}";

    public static string Deduction(decimal amount, string currency = "EUR") =>
        amount == 0 ? Money(0, currency) : "-" + Money(amount, currency);

    public static string Date(DateTimeOffset value) =>
        value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string Size(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / 1024d / 1024d:0.0} MiB"
            : $"{Math.Max(bytes / 1024d, 0.1):0.0} KiB";

    public static string StatusClass(string status) => status switch
    {
        "Draft" => "bg-secondary",
        "Submitted" => "bg-primary",
        "RequiresChanges" => "bg-warning text-dark",
        "Accepted" => "bg-info text-dark",
        "InProduction" => "bg-info text-dark",
        "Ready" => "bg-success",
        "Completed" => "bg-success",
        "Cancelled" => "bg-danger",
        _ => "bg-secondary"
    };
}
