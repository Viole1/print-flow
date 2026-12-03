using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PrintFlow.Domain.Catalog;
using PrintFlow.Domain.Orders;
using PrintFlow.Infrastructure.Identity;
using PrintFlow.Infrastructure.Persistence.Configurations;

namespace PrintFlow.Infrastructure.Persistence;

public sealed class PrintFlowDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>
{
    public PrintFlowDbContext(DbContextOptions<PrintFlowDbContext> options) : base(options)
    {
    }

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<Format> Formats => Set<Format>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ServiceOption> ServiceOptions => Set<ServiceOption>();
    public DbSet<ProductService> ProductServices => Set<ProductService>();
    public DbSet<PricingSettings> PricingSettings => Set<PricingSettings>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderItemService> OrderItemServices => Set<OrderItemService>();
    public DbSet<Artwork> Artworks => Set<Artwork>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(b =>
        {
            b.ToTable("users");
            b.Property(u => u.DisplayName).HasMaxLength(256).IsRequired();
        });

        builder.Entity<ApplicationRole>(b => b.ToTable("roles"));
        builder.Entity<IdentityUserRole<Guid>>(b => b.ToTable("user_roles"));
        builder.Entity<IdentityUserClaim<Guid>>(b => b.ToTable("user_claims"));
        builder.Entity<IdentityUserLogin<Guid>>(b => b.ToTable("user_logins"));
        builder.Entity<IdentityRoleClaim<Guid>>(b => b.ToTable("role_claims"));
        builder.Entity<IdentityUserToken<Guid>>(b => b.ToTable("user_tokens"));

        builder.ApplyConfiguration(new ProductConfiguration());
        builder.ApplyConfiguration(new MaterialConfiguration());
        builder.ApplyConfiguration(new FormatConfiguration());
        builder.ApplyConfiguration(new ProductVariantConfiguration());
        builder.ApplyConfiguration(new ServiceOptionConfiguration());
        builder.ApplyConfiguration(new ProductServiceConfiguration());
        builder.ApplyConfiguration(new PricingSettingsConfiguration());
        builder.ApplyConfiguration(new PromoCodeConfiguration());
        builder.ApplyConfiguration(new OrderConfiguration());
        builder.ApplyConfiguration(new OrderItemConfiguration());
        builder.ApplyConfiguration(new OrderItemServiceConfiguration());
        builder.ApplyConfiguration(new ArtworkConfiguration());
        builder.ApplyConfiguration(new QuoteConfiguration());
        builder.ApplyConfiguration(new OrderPriceLineConfiguration());
        builder.ApplyConfiguration(new IdempotencyRecordConfiguration());
        builder.ApplyConfiguration(new OrderHistoryConfiguration());
        builder.ApplyConfiguration(new NotificationConfiguration());
        builder.ApplyConfiguration(new OrderDocumentConfiguration());

        builder.HasSequence<long>("order_numbers").StartsAt(1).IncrementsBy(1);

        CatalogSeed.Apply(builder);
    }
}
