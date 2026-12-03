using Microsoft.EntityFrameworkCore;
using PrintFlow.Application.Notifications;
using PrintFlow.Domain.Orders;
using PrintFlow.Infrastructure.Persistence;

namespace PrintFlow.Infrastructure.Orders;

public sealed class EfNotificationRepository(PrintFlowDbContext db) : INotificationRepository
{
    public async Task<IReadOnlyList<Notification>> ListByUserAsync(Guid userId, int page, int pageSize, CancellationToken ct = default) =>
        await db.Set<Notification>().AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

    public Task<Notification?> GetAsync(Guid userId, Guid notificationId, CancellationToken ct = default) =>
        db.Set<Notification>().FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
