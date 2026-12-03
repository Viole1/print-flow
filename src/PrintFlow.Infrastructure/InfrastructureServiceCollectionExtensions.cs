using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrintFlow.Application.Catalog;
using PrintFlow.Application.Documents;
using PrintFlow.Application.Notifications;
using PrintFlow.Application.Orders;
using PrintFlow.Infrastructure.Catalog;
using PrintFlow.Infrastructure.Documents;
using PrintFlow.Infrastructure.Identity;
using PrintFlow.Infrastructure.Orders;
using PrintFlow.Infrastructure.Persistence;

namespace PrintFlow.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IdentityBuilder AddPrintFlowInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

        services.AddDbContext<PrintFlowDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(PrintFlowDbContext).Assembly.FullName)));

        services.AddScoped<ICatalogRepository, EfCatalogRepository>();
        services.AddScoped<IOrderRepository, EfOrderRepository>();
        services.AddScoped<INotificationRepository, EfNotificationRepository>();
        services.AddSingleton<IArtworkStorage, FileSystemArtworkStorage>();
        services.Configure<ArtworkStorageOptions>(configuration.GetSection(ArtworkStorageOptions.SectionName));
        services.AddSingleton<IDocumentStorage, FileSystemDocumentStorage>();
        services.Configure<DocumentStorageOptions>(configuration.GetSection(DocumentStorageOptions.SectionName));
        services.AddScoped<IDocumentRenderer, DocumentRendererAdapter>();

        return services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireNonAlphanumeric = false;
                options.User.RequireUniqueEmail = true;
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<PrintFlowDbContext>();
    }
}
