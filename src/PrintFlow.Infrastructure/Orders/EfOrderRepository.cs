using Microsoft.EntityFrameworkCore;
using PrintFlow.Application.Orders;
using PrintFlow.Domain.Orders;
using PrintFlow.Infrastructure.Persistence;

namespace PrintFlow.Infrastructure.Orders;

public sealed class EfOrderRepository(PrintFlowDbContext db) : IOrderRepository
{
    public Task<Order?> GetActiveDraftAsync(Guid customerId, CancellationToken ct = default) =>
        Query().FirstOrDefaultAsync(o => o.CustomerId == customerId && o.Status == OrderStatus.Draft, ct);

    public Task<Order?> GetByIdAsync(Guid orderId, CancellationToken ct = default) =>
        Query().FirstOrDefaultAsync(o => o.Id == orderId, ct);

    public async Task AddAsync(Order order, CancellationToken ct = default) =>
        await db.Orders.AddAsync(order, ct);

    public void TrackNew(object entity) => db.Add(entity);

    public async Task<(IReadOnlyList<Order> Items, int TotalCount)> ListByCustomerAsync(
        Guid customerId, OrderStatus? status, int page, int pageSize, CancellationToken ct = default)
    {
        var query = db.Orders.AsNoTracking().Where(o => o.CustomerId == customerId);
        if (status is not null)
        {
            query = query.Where(o => o.Status == status);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, total);
    }

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task<(IReadOnlyList<Order> Items, int TotalCount)> ListForOperatorAsync(
        OrderStatus? status, int page, int pageSize, CancellationToken ct = default)
    {
        var query = db.Orders.AsNoTracking().Where(o => o.Status != OrderStatus.Draft);
        if (status is not null)
        {
            query = db.Orders.AsNoTracking().Where(o => o.Status == status);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, total);
    }

    public Task<Quote?> GetQuoteAsync(Guid orderId, Guid quoteId, CancellationToken ct = default) =>
        db.Set<Quote>().AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && q.OrderId == orderId, ct);

    public Task<OrderDocument?> GetDocumentAsync(Guid orderId, DocumentFormat format, int templateVersion, CancellationToken ct = default) =>
        db.Set<OrderDocument>().AsNoTracking()
            .FirstOrDefaultAsync(d => d.OrderId == orderId && d.Format == format && d.TemplateVersion == templateVersion, ct);

    public async Task<IReadOnlyList<OrderHistory>> ListHistoryAsync(Guid orderId, CancellationToken ct = default) =>
        await db.Set<OrderHistory>().AsNoTracking()
            .Where(h => h.OrderId == orderId)
            .OrderBy(h => h.CreatedAt)
            .ToListAsync(ct);

    public Task<IdempotencyRecord?> FindIdempotencyRecordAsync(Guid userId, string operation, string key, CancellationToken ct = default) =>
        db.Set<IdempotencyRecord>().AsNoTracking()
            .FirstOrDefaultAsync(r => r.UserId == userId && r.Operation == operation && r.Key == key, ct);

    public async Task<string> NextOrderNumberAsync(CancellationToken ct = default)
    {
        var value = await db.Database
            .SqlQuery<long>($"SELECT nextval('order_numbers') AS \"Value\"")
            .FirstAsync(ct);
        return $"PF-{value:000000}";
    }

    private IQueryable<Order> Query() =>
        db.Orders
            .Include(o => o.Items).ThenInclude(i => i.Services)
            .Include(o => o.Items).ThenInclude(i => i.Artworks);
}
