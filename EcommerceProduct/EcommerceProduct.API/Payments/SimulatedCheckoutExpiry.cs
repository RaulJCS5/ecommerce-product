using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Repository.Interface;
using EcommerceProduct.API.Services;
using EcommerceProduct.API.Services.Interface;

namespace EcommerceProduct.API.Payments;

internal sealed class SimulatedCheckoutExpiry(CheckoutAvailability availability, IServiceScopeFactory scopes,
    ILogger<SimulatedCheckoutExpiry> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!availability.SimulatorEnabled)
            return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<IOrderRepository>();
                var expired = await repository.GetExpiredSimulationsAsync(
                    DateTime.UtcNow - CheckoutPayment.SimulationLifetime, stoppingToken);

                foreach (var order in expired)
                {
                    if (stoppingToken.IsCancellationRequested)
                        return;
                    var payment = order.Payment!;
                    try
                    {
                        await using var orderScope = scopes.CreateAsyncScope();
                        var orders = orderScope.ServiceProvider.GetRequiredService<IOrderService>();
                        await orders.ApplyCheckoutResultAsync(order.Id, payment.RequestKey, payment.SessionId!,
                            payment.Currency, (long)(order.TotalAmount * 100), PaymentStatus.Expired);
                    }
                    catch (OrderConflictException ex)
                    {
                        logger.LogWarning(ex, "Could not expire simulated checkout {OrderId}.", order.Id);
                    }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not check simulated checkout expiry. The next interval will retry.");
            }
        }
    }
}
