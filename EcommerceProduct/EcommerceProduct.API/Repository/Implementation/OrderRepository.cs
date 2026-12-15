using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Repository.Interface;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EcommerceProduct.API.Repository.Implementation
{
    public class OrderRepository : IOrderRepository
    {
        private readonly ProductContext _context;

        public OrderRepository(ProductContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<IEnumerable<Order>> GetOrdersAsync()
        {
            return await _context.Orders
                .Include(order => order.Payment)
                .Include(o => o.Customer)
                    .ThenInclude(c => c!.User)
                .Include(o => o.OrderItems)
                    .ThenInclude(oi => oi.Product)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();
        }

        public Task<AdminPage<Order>> GetAdminOrdersAsync(AdminOrderQuery page)
        {
            var orders = _context.Orders.AsNoTracking().Include(order => order.Payment)
                .Include(order => order.Customer).ThenInclude(customer => customer!.User)
                .Include(order => order.OrderItems).ThenInclude(item => item.Product).AsQueryable();
            if (page.Status is { } status)
                orders = orders.Where(order => order.Status == status);
            if (page.CustomerId is { } customerId)
                orders = orders.Where(order => order.CustomerId == customerId);
            if (page.SearchTerm is { } term)
                orders = orders.Where(order => order.OrderNumber.ToLower().Contains(term) ||
                    order.Customer!.User.Email.ToLower().Contains(term) ||
                    order.Customer.User.Username.ToLower().Contains(term));

            return orders.OrderByDescending(order => order.OrderDate).ThenByDescending(order => order.Id)
                .ToAdminPageAsync(page);
        }

        public async Task<IEnumerable<Order>> GetOrdersForCustomerAsync(int customerId)
        {
            return await _context.Orders
                .Where(o => o.CustomerId == customerId)
                .Include(order => order.Payment)
                .Include(order => order.Customer).ThenInclude(customer => customer!.User)
                .Include(o => o.OrderItems)
                    .ThenInclude(oi => oi.Product)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();
        }

        public async Task<Order?> GetOrderAsync(int orderId, bool includeOrderItems = false)
        {
            var orders = _context.Orders.AsNoTracking()
                .Include(order => order.Payment)
                .Include(order => order.Customer)
                .ThenInclude(customer => customer!.User);
            if (includeOrderItems)
            {
                return await orders
                    .Include(o => o.OrderItems)
                        .ThenInclude(oi => oi.Product)
                    .FirstOrDefaultAsync(o => o.Id == orderId);
            }

            return await orders.FirstOrDefaultAsync(o => o.Id == orderId);
        }

        public async Task<bool> OrderExistsAsync(int orderId)
        {
            return await _context.Orders.AnyAsync(o => o.Id == orderId);
        }

        public Task<IDbContextTransaction> BeginTransactionAsync() => _context.Database.BeginTransactionAsync();

        public Task<Order?> GetOrderForUpdateAsync(int orderId) =>
            _context.Orders.Include(order => order.Payment).Include(order => order.OrderItems)
                .SingleOrDefaultAsync(order => order.Id == orderId);

        public Task<Order?> GetCheckoutAsync(int customerId, Guid requestKey) =>
            _context.Orders.AsNoTracking().Include(order => order.Payment).Include(order => order.OrderItems)
                .SingleOrDefaultAsync(order => order.CustomerId == customerId && order.Payment != null &&
                    order.Payment.RequestKey == requestKey);

        public Task<List<Order>> GetExpiredSimulationsAsync(DateTime openedBefore, CancellationToken cancellationToken) =>
            _context.Orders.AsNoTracking().Include(order => order.Payment)
                .Where(order => order.OrderDate <= openedBefore && order.Payment != null &&
                    order.Payment.Status == PaymentStatus.AwaitingPayment && order.Payment.SessionId != null &&
                    order.Payment.SessionId.StartsWith(CheckoutPayment.SimulatorPrefix))
                .OrderBy(order => order.OrderDate).Take(50).ToListAsync(cancellationToken);

        public async Task<bool> TrySetCheckoutSessionAsync(int orderId, string sessionId, string sessionUrl) =>
            await _context.Set<CheckoutPayment>()
                .Where(payment => payment.OrderId == orderId && (payment.SessionId == null || payment.SessionId == sessionId))
                .ExecuteUpdateAsync(setters => setters.SetProperty(payment => payment.SessionId, sessionId)
                    .SetProperty(payment => payment.SessionUrl, sessionUrl)) == 1;

        public Task<Product?> GetProductForOrderAsync(int productId) =>
            _context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Id == productId && product.IsActive);

        public async Task<bool> TryDebitStockAsync(int productId, int quantity) =>
            await _context.Products
                .Where(product => product.Id == productId && product.IsActive && product.StockQuantity >= quantity)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(product => product.StockQuantity, product => product.StockQuantity - quantity)) == 1;

        public async Task<bool> TryRestoreStockAsync(int productId, int quantity) =>
            await _context.Products
                .Where(product => product.Id == productId && product.StockQuantity <= int.MaxValue - quantity)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(product => product.StockQuantity, product => product.StockQuantity + quantity)) == 1;

        public void AddOrder(Order order) => _context.Orders.Add(order);

        public void DeleteOrder(Order order) => _context.Orders.Remove(order);

        public Task SaveChangesAsync() => _context.SaveChangesAsync();
    }
}
