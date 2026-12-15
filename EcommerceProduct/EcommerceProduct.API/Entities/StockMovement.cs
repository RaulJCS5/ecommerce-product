namespace EcommerceProduct.API.Entities;

public sealed class StockMovement
{
    private StockMovement() { }

    public StockMovement(int productId, int stockBefore, int stockAfter, StockMovementReason reason,
        int? actorUserId, Order? order = null, string? note = null)
    {
        ProductId = productId;
        StockBefore = stockBefore;
        StockAfter = stockAfter;
        Reason = reason;
        ActorUserId = actorUserId;
        Order = order;
        OrderNumber = order?.OrderNumber;
        Note = note;
        OccurredAtUtc = DateTime.UtcNow;
    }

    public long Id { get; private set; }
    public int ProductId { get; private set; }
    public Product Product { get; init; } = null!;
    public int StockBefore { get; private set; }
    public int StockAfter { get; private set; }
    public StockMovementReason Reason { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }
    public int? ActorUserId { get; private set; }
    public User? ActorUser { get; private set; }
    public int? OrderId { get; private set; }
    public Order? Order { get; private set; }
    public string? OrderNumber { get; private set; }
    public string? Note { get; private set; }
}

public enum StockMovementReason
{
    InitialStock = 1,
    Adjustment = 2,
    Order = 3,
    Cancellation = 4
}
