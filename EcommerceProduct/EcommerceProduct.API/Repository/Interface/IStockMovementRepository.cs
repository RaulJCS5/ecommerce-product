using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;

namespace EcommerceProduct.API.Repository.Interface;

public interface IStockMovementRepository
{
    void Add(StockMovement movement);
    Task<bool> HasMovementsAsync(int productId);
    Task<int?> GetCurrentStockAsync(int productId);
    Task<StockHistorySummary?> GetSummaryAsync(int productId);
    Task<AdminPage<StockMovement>> GetPageAsync(int productId, StockHistoryQuery page);
}
