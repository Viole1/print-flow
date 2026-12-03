using Microsoft.Extensions.DependencyInjection;
using PrintFlow.Application.Catalog;
using PrintFlow.Application.Common;
using PrintFlow.Application.Configuration;
using PrintFlow.Application.Documents;
using PrintFlow.Application.Notifications;
using PrintFlow.Application.Orders;
using PrintFlow.Application.Pricing;

namespace PrintFlow.Application;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddPrintFlowApplication(this IServiceCollection services)
    {
        services.AddScoped<CatalogAppService>();
        services.AddScoped<ConfigurationAppService>();
        services.AddScoped<PricingAppService>();
        services.AddScoped<OrderAppService>();
        services.AddScoped<IdempotencyGuard>();
        services.AddScoped<CheckoutFacade>();
        services.AddScoped<OperatorOrderAppService>();
        services.AddScoped<NotificationAppService>();
        services.AddScoped<HtmlDocumentExportService>();
        services.AddScoped<PdfDocumentExportService>();
        services.AddScoped<TextDocumentExportService>();
        services.AddScoped<DocumentAppService>();
        return services;
    }
}
