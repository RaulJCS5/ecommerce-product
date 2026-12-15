using System.Net;
using System.Net.Http.Json;
using EcommerceProduct.API.Controllers;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Repository.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EcommerceProduct.API.Tests;

public class SimulatedCheckoutTests
{
    [Theory]
    [InlineData("approved", PaymentStatus.Paid, OrderStatus.Processing, 0)]
    [InlineData("expired", PaymentStatus.Expired, OrderStatus.Cancelled, 1)]
    public async Task TheOwnedCheckoutCanBeDeclinedAndThenSettledWithoutChangingStockTwice(string outcome,
        PaymentStatus paymentStatus, OrderStatus orderStatus, int stock)
    {
        await using var app = new TestApplication(environmentName: "Development");
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        using var other = app.CreateUserClient(2);
        using var anonymous = app.CreateClient();
        var key = Guid.NewGuid();

        var checkout = await TestApplication.CreateCheckoutAsync(owner, key);
        Assert.True(checkout.Simulated);
        Assert.Null(checkout.CheckoutUrl);
        Assert.Equal(12.35m, checkout.TotalAmount);
        Assert.Equal(PaymentStatus.AwaitingPayment, checkout.PaymentStatus);
        Assert.Equal(checkout, await TestApplication.CreateCheckoutAsync(owner, key));
        Assert.Equal((0, 1), await InventoryAsync(app));
        var route = $"/api/checkout/{checkout.OrderId}/simulate";

        using var unauthenticated = await anonymous.PostAsJsonAsync(route, new { outcome = "approved" });
        using var notOwner = await other.PostAsJsonAsync(route, new { outcome = "approved" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, notOwner.StatusCode);

        using var declinedResponse = await owner.PostAsJsonAsync(route, new { outcome = "declined" });
        var declined = await ReadCheckoutAsync(declinedResponse);
        Assert.True(declined.Declined);
        Assert.Equal(PaymentStatus.AwaitingPayment, declined.PaymentStatus);
        Assert.Equal((0, 1), await InventoryAsync(app));

        using var settledResponse = await owner.PostAsJsonAsync(route, new { outcome });
        using var repeatedResponse = await owner.PostAsJsonAsync(route, new { outcome });
        var settled = await ReadCheckoutAsync(settledResponse);
        Assert.Equal(paymentStatus, settled.PaymentStatus);
        Assert.Equal(settled, await ReadCheckoutAsync(repeatedResponse));
        var order = await owner.GetFromJsonAsync<OrderDto>($"/api/orders/{checkout.OrderId}");
        Assert.Equal(orderStatus, order!.Status);
        Assert.Equal(paymentStatus, order.PaymentStatus);
        Assert.Equal((stock, 1), await InventoryAsync(app));
    }

    [Fact]
    public async Task AnOverdueSimulatedCheckoutCannotBePaid()
    {
        await using var app = new TestApplication(environmentName: "Development");
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        var checkout = await TestApplication.CreateCheckoutAsync(owner, Guid.NewGuid());
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
            await db.Orders.Where(order => order.Id == checkout.OrderId).ExecuteUpdateAsync(setters =>
                setters.SetProperty(order => order.OrderDate, DateTime.UtcNow.AddHours(-2)));
            var repository = scope.ServiceProvider.GetRequiredService<IOrderRepository>();
            var scheduledForExpiry = await repository.GetExpiredSimulationsAsync(DateTime.UtcNow.AddHours(-1), CancellationToken.None);
            Assert.Equal(checkout.OrderId, Assert.Single(scheduledForExpiry).Id);
        }

        using var approved = await owner.PostAsJsonAsync($"/api/checkout/{checkout.OrderId}/simulate", new { outcome = "approved" });
        Assert.Equal(PaymentStatus.Expired, (await ReadCheckoutAsync(approved)).PaymentStatus);
        Assert.Equal((1, 1), await InventoryAsync(app));
    }

    [Fact]
    public async Task TheSimulatorIsUnavailableInProduction()
    {
        await using var app = new TestApplication(environmentName: "Production", enableSimulator: true);
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        using var response = await owner.PostAsJsonAsync("/api/checkout/1/simulate", new { outcome = "approved" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal((1, 0), await InventoryAsync(app));
    }

    private static async Task<CheckoutController.CheckoutResponse> ReadCheckoutAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<CheckoutController.CheckoutResponse>(
            await response.Content.ReadFromJsonAsync<CheckoutController.CheckoutResponse>());
    }

    private static async Task<(int Stock, int Orders)> InventoryAsync(TestApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        return (await db.Products.Where(product => product.Id == 1).Select(product => product.StockQuantity).SingleAsync(),
            await db.Orders.CountAsync());
    }
}
