using PrintFlow.Domain.Orders;

namespace PrintFlow.Application.Orders;

public interface IOrderRepository
{
    Task<Order?> GetActiveDraftAsync(Guid customerId, CancellationToken ct = default);

    Task<Order?> GetByIdAsync(Guid orderId, CancellationToken ct = default);

    Task AddAsync(Order order, CancellationToken ct = default);

    /// <summary>
    /// Explicitly marks a newly constructed child entity (item/service/artwork) as Added.
    /// Required because simply adding it to an already-tracked parent's collection navigation
    /// is ambiguous for EF Core (it may be treated as Unchanged instead of Added).
    /// </summary>
    void TrackNew(object entity);

    Task<(IReadOnlyList<Order> Items, int TotalCount)> ListByCustomerAsync(
        Guid customerId, OrderStatus? status, int page, int pageSize, CancellationToken ct = default);

    /// <summary>
    /// Operator queue (spec section 8 "Оператор"): all customers' orders, excluding Draft unless
    /// explicitly filtered to it (an operator only ever acts on non-Draft orders).
    /// </summary>
    Task<(IReadOnlyList<Order> Items, int TotalCount)> ListForOperatorAsync(
        OrderStatus? status, int page, int pageSize, CancellationToken ct = default);

    Task<Quote?> GetQuoteAsync(Guid orderId, Guid quoteId, CancellationToken ct = default);

    /// <summary>Cached rendered document lookup (spec section 7 `order_documents`, FR-13).</summary>
    Task<OrderDocument?> GetDocumentAsync(Guid orderId, DocumentFormat format, int templateVersion, CancellationToken ct = default);


    /// <summary>Full audit trail for an order, oldest first (spec FR-15, table `order_history`).</summary>
    Task<IReadOnlyList<OrderHistory>> ListHistoryAsync(Guid orderId, CancellationToken ct = default);

    Task<IdempotencyRecord?> FindIdempotencyRecordAsync(Guid userId, string operation, string key, CancellationToken ct = default);

    /// <summary>Allocates the next order number from the `order_numbers` DB sequence (spec section 7).</summary>
    Task<string> NextOrderNumberAsync(CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
