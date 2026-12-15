using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;

namespace EcommerceProduct.API.Services.Interface
{
    public interface IOrderService
    {
        Task<IEnumerable<Order>> GetOrdersAsync();
        Task<AdminPage<Order>> GetAdminOrdersAsync(AdminOrderQuery query);
        Task<IEnumerable<Order>> GetOrdersForCustomerAsync(int customerId);
        Task<Order?> GetOrderAsync(int orderId, bool includeOrderItems = false);
        Task<Order> CreateOrderAsync(OrderForCreationDto orderDto, int customerId, int? actorUserId = null);
        Task<Order> PrepareCheckoutAsync(OrderForCreationDto orderDto, int customerId, Guid requestKey, string currency,
            bool simulate = false, int? actorUserId = null);
        Task<Order> RecordCheckoutSessionAsync(int orderId, string sessionId, string sessionUrl);
        Task ApplyCheckoutResultAsync(int orderId, Guid requestKey, string sessionId, string currency,
            long amountMinor, PaymentStatus paymentStatus, int? actorUserId = null);
        Task<bool> UpdateOrderAsync(int orderId, OrderForUpdateDto orderDto, int? actorUserId = null);
        Task<bool> CancelOrderAsync(int orderId, int? actorUserId = null);
        Task<bool> CancelOrderAsAdminAsync(int orderId, int? actorUserId = null);
        Task<bool> DeleteCancelledTestOrderAsync(int orderId);
        Task<bool> OrderExistsAsync(int orderId);
    }
}
