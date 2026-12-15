using EcommerceProduct.API.Repository.Interface;
using EcommerceProduct.API.Services.Interface;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;

namespace EcommerceProduct.API.Services.Implementation
{
    public class OrderService : IOrderService
    {
        private readonly IOrderRepository _orderRepository;
        private readonly IStockMovementRepository _stockMovements;

        public OrderService(IOrderRepository orderRepository, IStockMovementRepository stockMovements)
        {
            _orderRepository = orderRepository ?? throw new ArgumentNullException(nameof(orderRepository));
            _stockMovements = stockMovements;
        }

        public async Task<IEnumerable<Order>> GetOrdersAsync()
        {
            return await _orderRepository.GetOrdersAsync();
        }

        public Task<AdminPage<Order>> GetAdminOrdersAsync(AdminOrderQuery query) => _orderRepository.GetAdminOrdersAsync(query);

        public async Task<IEnumerable<Order>> GetOrdersForCustomerAsync(int customerId)
        {
            return await _orderRepository.GetOrdersForCustomerAsync(customerId);
        }

        public async Task<Order?> GetOrderAsync(int orderId, bool includeOrderItems = false)
        {
            return await _orderRepository.GetOrderAsync(orderId, includeOrderItems);
        }

        public Task<Order> CreateOrderAsync(OrderForCreationDto orderDto, int customerId, int? actorUserId = null) =>
            CreateOrderAsync(orderDto, customerId, null, actorUserId);

        public Task<Order> PrepareCheckoutAsync(OrderForCreationDto orderDto, int customerId, Guid requestKey, string currency,
            bool simulate = false, int? actorUserId = null)
        {
            if (requestKey == Guid.Empty || string.IsNullOrWhiteSpace(orderDto.ShippingAddress))
                throw new InvalidOperationException("Checkout requires a request key and a shipping address.");

            return CreateOrderAsync(orderDto, customerId, new CheckoutPayment
            {
                CustomerId = customerId,
                RequestKey = requestKey,
                Currency = currency,
                SessionId = simulate ? CheckoutPayment.SimulatedSessionId(customerId, requestKey) : null
            }, actorUserId);
        }

        private async Task<Order> CreateOrderAsync(OrderForCreationDto orderDto, int customerId, CheckoutPayment? payment,
            int? actorUserId)
        {
            if (orderDto.OrderItems is not { Count: > 0 } ||
                orderDto.OrderItems.Any(item => item == null || item.ProductId <= 0 || item.Quantity is < 1 or > 1000))
                throw new InvalidOperationException("An order requires at least one valid item.");

            var items = orderDto.OrderItems.GroupBy(item => item.ProductId)
                .Select(group => (ProductId: group.Key, Quantity: group.Sum(item => (long)item.Quantity)))
                .OrderBy(item => item.ProductId)
                .ToArray();
            if (payment != null && items.Length > 100)
                throw new InvalidOperationException("Checkout supports at most 100 distinct products.");

            await using var transaction = await _orderRepository.BeginTransactionAsync();
            if (payment != null && await _orderRepository.GetCheckoutAsync(customerId, payment.RequestKey) is { } existing)
            {
                var existingItems = existing.OrderItems.OrderBy(item => item.ProductId)
                    .Select(item => (item.ProductId, Quantity: (long)item.Quantity));
                if (!items.SequenceEqual(existingItems) || existing.ShippingAddress != orderDto.ShippingAddress ||
                    existing.Notes != orderDto.Notes || existing.Payment!.IsSimulated != payment.IsSimulated)
                    throw new OrderConflictException("This checkout key already belongs to a different order.");

                return existing;
            }

            var orderNumber = $"ORD-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString()[..8].ToUpperInvariant()}";
            var order = new Order(orderNumber, customerId)
            {
                Notes = orderDto.Notes,
                ShippingAddress = orderDto.ShippingAddress,
                StockDebited = true,
                Payment = payment
            };

            var movements = new List<StockMovement>(items.Length);
            foreach (var item in items)
            {
                var product = await _orderRepository.GetProductForOrderAsync(item.ProductId);
                if (product == null)
                    throw new InvalidOperationException($"Product with ID {item.ProductId} is unavailable.");

                if (payment != null && (product.Price <= 0 || decimal.Round(product.Price, 2) != product.Price))
                    throw new OrderConflictException($"Product '{product.Name}' has an invalid checkout price.");

                if (item.Quantity > int.MaxValue ||
                    !await _orderRepository.TryDebitStockAsync(item.ProductId, (int)item.Quantity))
                {
                    throw new OrderConflictException($"Insufficient stock for product '{product.Name}'.");
                }

                var orderItem = new OrderItem((int)item.Quantity, product.Price, 0, item.ProductId);
                order.OrderItems.Add(orderItem);
                order.TotalAmount += orderItem.TotalPrice;
                movements.Add(new StockMovement(item.ProductId, product.StockQuantity,
                    product.StockQuantity - orderItem.Quantity, StockMovementReason.Order, actorUserId, order));
            }

            if (payment != null && order.TotalAmount is < 0.50m or > 999999.99m)
                throw new OrderConflictException("The total is outside the supported range for checkout.");

            _orderRepository.AddOrder(order);
            foreach (var movement in movements)
                _stockMovements.Add(movement);
            await _orderRepository.SaveChangesAsync();
            await transaction.CommitAsync();

            return order;
        }

        public Task<bool> UpdateOrderAsync(int orderId, OrderForUpdateDto orderDto, int? actorUserId = null) =>
            UpdateOrderAsync(orderId, orderDto, actorUserId, expireSimulatedPayment: false);

        private async Task<bool> UpdateOrderAsync(int orderId, OrderForUpdateDto orderDto, int? actorUserId,
            bool expireSimulatedPayment)
        {
            await using var transaction = await _orderRepository.BeginTransactionAsync();
            var order = await _orderRepository.GetOrderForUpdateAsync(orderId);
            if (order == null)
                return false;

            var notes = string.IsNullOrWhiteSpace(orderDto.Notes) ? null : orderDto.Notes.Trim();
            var address = string.IsNullOrWhiteSpace(orderDto.ShippingAddress) ? null : orderDto.ShippingAddress.Trim();
            var changesDetails = (orderDto.Notes != null && notes != order.Notes) ||
                (orderDto.ShippingAddress != null && address != order.ShippingAddress);
            if (changesDetails && (order.Status is not (OrderStatus.Pending or OrderStatus.Processing) ||
                                    order.Payment?.Status == PaymentStatus.AwaitingPayment))
                throw new OrderConflictException("Os detalhes só podem ser alterados antes da expedição e fora de um pagamento pendente.");

            if (expireSimulatedPayment && order.Payment is { IsSimulated: true, Status: PaymentStatus.AwaitingPayment })
                order.Payment.Status = PaymentStatus.Expired;

            await TransitionAsync(order, orderDto.Status, actorUserId);
            if (orderDto.Notes != null)
                order.Notes = notes;
            if (orderDto.ShippingAddress != null)
                order.ShippingAddress = address;

            await _orderRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public Task<bool> CancelOrderAsync(int orderId, int? actorUserId = null) =>
            UpdateOrderAsync(orderId, new OrderForUpdateDto { Status = OrderStatus.Cancelled }, actorUserId);

        public Task<bool> CancelOrderAsAdminAsync(int orderId, int? actorUserId = null) =>
            UpdateOrderAsync(orderId, new OrderForUpdateDto { Status = OrderStatus.Cancelled }, actorUserId, expireSimulatedPayment: true);

        public async Task<bool> DeleteCancelledTestOrderAsync(int orderId)
        {
            await using var transaction = await _orderRepository.BeginTransactionAsync();
            var order = await _orderRepository.GetOrderForUpdateAsync(orderId);
            if (order == null)
                return false;
            if (order.Status != OrderStatus.Cancelled || order.StockDebited ||
                (order.Payment != null && order.Payment is not { IsSimulated: true, Status: PaymentStatus.Expired }))
                throw new ResourceConflictException("Só é possível eliminar encomendas de teste canceladas e sem um pagamento confirmado.");

            _orderRepository.DeleteOrder(order);
            await _orderRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<Order> RecordCheckoutSessionAsync(int orderId, string sessionId, string sessionUrl)
        {
            await using var transaction = await _orderRepository.BeginTransactionAsync();
            if (!await _orderRepository.TrySetCheckoutSessionAsync(orderId, sessionId, sessionUrl))
                throw new OrderConflictException("This order does not match the Checkout Session.");

            var order = await _orderRepository.GetOrderAsync(orderId);
            await transaction.CommitAsync();
            return order!;
        }

        public async Task ApplyCheckoutResultAsync(int orderId, Guid requestKey, string sessionId, string currency,
            long amountMinor, PaymentStatus paymentStatus, int? actorUserId = null)
        {
            await using var transaction = await _orderRepository.BeginTransactionAsync();
            var order = await _orderRepository.GetOrderForUpdateAsync(orderId);
            if (order?.Payment is not { } payment || payment.RequestKey != requestKey || payment.Currency != currency ||
                order.TotalAmount * 100 != amountMinor || (payment.SessionId != null && payment.SessionId != sessionId))
            {
                throw new OrderConflictException("The payment does not match the order.");
            }

            if (payment.IsSimulated && paymentStatus == PaymentStatus.Paid &&
                DateTime.UtcNow - order.OrderDate >= CheckoutPayment.SimulationLifetime)
                paymentStatus = PaymentStatus.Expired;

            if (paymentStatus is not (PaymentStatus.Paid or PaymentStatus.Expired) ||
                (payment.Status == PaymentStatus.Expired && paymentStatus == PaymentStatus.Paid))
            {
                throw new OrderConflictException("The payment requires manual reconciliation.");
            }

            if (payment.Status != PaymentStatus.AwaitingPayment)
                return;

            payment.Status = paymentStatus;
            payment.SessionId = sessionId;
            await TransitionAsync(order, paymentStatus == PaymentStatus.Paid ? OrderStatus.Processing : OrderStatus.Cancelled,
                actorUserId, note: paymentStatus == PaymentStatus.Expired ? "Sessão de pagamento expirada." : null);
            await _orderRepository.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        private async Task TransitionAsync(Order order, OrderStatus next, int? actorUserId, string? note = null)
        {
            if (order.Status == next)
                return;

            if (order.Payment is { Status: PaymentStatus.AwaitingPayment })
                throw new OrderConflictException("An open checkout must be settled or expired before its order can advance.");
            if (next == OrderStatus.Cancelled && order.Payment is { Status: PaymentStatus.Paid })
                throw new OrderConflictException("A paid order requires a refund before cancellation.");

            var allowed = (order.Status, next) switch
            {
                (OrderStatus.Pending, OrderStatus.Processing or OrderStatus.Cancelled) => true,
                (OrderStatus.Processing, OrderStatus.Shipped or OrderStatus.Cancelled) => true,
                (OrderStatus.Shipped, OrderStatus.Delivered) => true,
                _ => false
            };
            if (!allowed)
                throw new OrderConflictException($"An order cannot move from {order.Status} to {next}.");

            if (next == OrderStatus.Cancelled && order.StockDebited)
            {
                var movements = new List<StockMovement>();
                foreach (var items in order.OrderItems.GroupBy(item => item.ProductId).OrderBy(group => group.Key))
                {
                    var quantity = items.Sum(item => (long)item.Quantity);
                    var stockBefore = await _stockMovements.GetCurrentStockAsync(items.Key);
                    if (quantity is <= 0 or > int.MaxValue || stockBefore is not int previousStock ||
                        !await _orderRepository.TryRestoreStockAsync(items.Key, (int)quantity))
                        throw new OrderConflictException($"Stock for product {items.Key} could not be restored.");

                    movements.Add(new StockMovement(items.Key, previousStock, previousStock + (int)quantity,
                        StockMovementReason.Cancellation, actorUserId, order, note));
                }
                foreach (var movement in movements)
                    _stockMovements.Add(movement);
                order.StockDebited = false;
            }

            order.Status = next;
        }

        public async Task<bool> OrderExistsAsync(int orderId)
        {
            return await _orderRepository.OrderExistsAsync(orderId);
        }
    }
}
