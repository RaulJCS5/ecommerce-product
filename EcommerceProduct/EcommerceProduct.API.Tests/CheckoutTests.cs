using System.Net;
using System.Net.Http.Json;
using EcommerceProduct.API.Controllers;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EcommerceProduct.API.Tests;

public class CheckoutTests
{
    [Theory]
    [InlineData(PaymentStatus.Paid, OrderStatus.Processing, 0)]
    [InlineData(PaymentStatus.Expired, OrderStatus.Cancelled, 1)]
    public async Task ConfirmationUpdatesOrderAndStockOnlyOnce(PaymentStatus payment, OrderStatus orderStatus, int stock)
    {
        var gateway = new TestCheckoutGateway();
        await using var app = new TestApplication(enableStripe: true, checkoutGateway: gateway);
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        var key = Guid.NewGuid();

        var checkout = await TestApplication.CreateCheckoutAsync(owner, key);
        var repeatedCheckout = await TestApplication.CreateCheckoutAsync(owner, key);
        Assert.Equal(checkout, repeatedCheckout);
        Assert.Equal(1, gateway.SessionCount);
        using var other = app.CreateUserClient(2);
        using var unrelated = await other.GetAsync($"/api/checkout/{checkout.OrderId}");
        Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
        Assert.Equal(checkout, await owner.GetFromJsonAsync<CheckoutController.CheckoutResponse>(
            $"/api/checkout/{checkout.OrderId}"));
        using var bypass = await owner.PostAsJsonAsync("/api/orders", new OrderForCreationDto
        {
            OrderItems = [new OrderItemForCreationDto { ProductId = 1, Quantity = 1 }]
        });
        Assert.Equal(HttpStatusCode.Conflict, bypass.StatusCode);
        using var cancellation = await owner.PatchAsync($"/api/orders/{checkout.OrderId}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancellation.StatusCode);

        gateway.Confirmation = new(checkout.OrderId, key, TestCheckoutGateway.SessionId, "eur", 1235, payment);
        using var anonymous = app.CreateClient();
        using var confirmed = await anonymous.PostAsync("/api/checkout/stripe/webhook", new StringContent("{}"));
        using var repeated = await anonymous.PostAsync("/api/checkout/stripe/webhook", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);

        var persisted = await owner.GetFromJsonAsync<OrderDto>($"/api/orders/{checkout.OrderId}");
        Assert.Equal(orderStatus, persisted!.Status);
        Assert.Equal(payment, persisted.PaymentStatus);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        Assert.Equal(1, await db.Orders.CountAsync());
        Assert.Equal(stock, await db.Products.Where(product => product.Id == 1).Select(product => product.StockQuantity).SingleAsync());
    }

    [Fact]
    public async Task AWebhookWithAnInvalidSignatureIsRejected()
    {
        await using var app = new TestApplication(enableStripe: true);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        using var response = await client.PostAsync("/api/checkout/stripe/webhook", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AConfirmationWithAnIncorrectTotalDoesNotMarkAnOrderPaid()
    {
        var gateway = new TestCheckoutGateway();
        await using var app = new TestApplication(enableStripe: true, checkoutGateway: gateway);
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        var key = Guid.NewGuid();
        var checkout = await TestApplication.CreateCheckoutAsync(owner, key);

        gateway.Confirmation = new(checkout.OrderId, key, TestCheckoutGateway.SessionId, "eur", 1, PaymentStatus.Paid);
        using var anonymous = app.CreateClient();
        using var response = await anonymous.PostAsync("/api/checkout/stripe/webhook", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var persisted = await owner.GetFromJsonAsync<OrderDto>($"/api/orders/{checkout.OrderId}");
        Assert.Equal(PaymentStatus.AwaitingPayment, persisted!.PaymentStatus);
    }

}

internal sealed class TestCheckoutGateway : ICheckoutGateway
{
    private int _sessionCount;
    public const string SessionId = "cs_test_store";
    public int SessionCount => _sessionCount;
    public CheckoutConfirmation? Confirmation { get; set; }

    public Task<HostedCheckoutSession> CreateAsync(Order order, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _sessionCount);
        return Task.FromResult(new HostedCheckoutSession(SessionId, "https://checkout.stripe.com/test"));
    }

    public Task<CheckoutConfirmation?> ReadConfirmationAsync(string body, string signature, CancellationToken cancellationToken) =>
        Task.FromResult(Confirmation);
}
