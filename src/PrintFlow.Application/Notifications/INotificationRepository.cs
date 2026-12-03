using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Notifications;

/// <summary>Small, scenario-specific storage interface for notifications (spec section 2).</summary>
public interface INotificationRepository
{
    Task<IReadOnlyList<Notification>> ListByUserAsync(Guid userId, int page, int pageSize, CancellationToken ct = default);

    Task<Notification?> GetAsync(Guid userId, Guid notificationId, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}

