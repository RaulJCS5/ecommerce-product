using System.ComponentModel.DataAnnotations;
using EcommerceProduct.API.Entities;

namespace EcommerceProduct.API.Models;

public sealed class StockHistoryQuery : AdminPageQuery
{
    [EnumDataType(typeof(StockMovementReason))]
    public StockMovementReason? Reason { get; set; }
}

public sealed record StockHistorySummary(int ProductId, string ProductName, int CurrentStock, int OpeningBalance);

public sealed record StockMovementDto(
    long Id,
    StockMovementReason Reason,
    int QuantityChanged,
    int StockBefore,
    int StockAfter,
    DateTime OccurredAtUtc,
    int? ActorUserId,
    string? ActorUsername,
    int? OrderId,
    string? OrderNumber,
    string? Note);

public sealed record StockHistoryDto(StockHistorySummary Summary, AdminPage<StockMovementDto> Movements);
