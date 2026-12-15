using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using Microsoft.EntityFrameworkCore.Storage;

namespace EcommerceProduct.API.Repository.Interface
{
    public interface IOrderRepository
    {
        Task<IEnumerable<Order>> GetOrdersAsync();
        Task<AdminPage<Order>> GetAdminOrdersAsync(AdminOrderQuery query);
        Task<IEnumerable<Order>> GetOrdersForCustomerAsync(int customerId);
        Task<Order?> GetOrderAsync(int orderId, bool includeOrderItems = false);
        Task<bool> OrderExistsAsync(int orderId);
        Task<IDbContextTransaction> BeginTransactionAsync();
        Task<Order?> GetOrderForUpdateAsync(int orderId);
        Task<Order?> GetCheckoutAsync(int customerId, Guid requestKey);
        Task<List<Order>> GetExpiredSimulationsAsync(DateTime openedBefore, CancellationToken cancellationToken);
        Task<bool> TrySetCheckoutSessionAsync(int orderId, string sessionId, string sessionUrl);
        Task<Product?> GetProductForOrderAsync(int productId);
        Task<bool> TryDebitStockAsync(int productId, int quantity);
        Task<bool> TryRestoreStockAsync(int productId, int quantity);
        void AddOrder(Order order);
        void DeleteOrder(Order order);
        Task SaveChangesAsync();
    }
}
