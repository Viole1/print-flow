namespace PrintFlow.Domain.Orders;

public enum OrderStatus
{
    Draft,
    Submitted,
    Accepted,
    RequiresChanges,
    InProduction,
    Ready,
    Completed,
    Cancelled
}

public enum FulfillmentMethod
{
    Pickup,
    Delivery
}

/// <summary>Order confirmation document format (spec section 8, `GET /orders/{id}/documents/{format}`).</summary>
public enum DocumentFormat
{
    Html,
    Pdf,
    Text
}
