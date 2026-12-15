using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Stripe;
using Xunit;
using OrderStatus = EcommerceProduct.API.Entities.OrderStatus;

namespace EcommerceProduct.API.Tests;

public class StripeWebhookTests
{
    [Theory]
    [InlineData(true, "checkout.session.completed", PaymentStatus.Paid, OrderStatus.Processing, 0)]
    [InlineData(false, "checkout.session.expired", PaymentStatus.Expired, OrderStatus.Cancelled, 1)]
    public async Task VerifiedStripeEventSettlesTheReservedOrderExactlyOnce(bool paid, string eventType,
        PaymentStatus paymentStatus, OrderStatus orderStatus, int stock)
    {
        var provider = new StripeApiStub();
        using var providerClient = new HttpClient(provider);
        await using var app = new TestApplication(enableStripe: true,
            stripeTransport: new SystemNetHttpClient(providerClient, maxNetworkRetries: 0));
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        using var anonymous = app.CreateClient();

        var key = Guid.NewGuid();
        var checkout = await TestApplication.CreateCheckoutAsync(owner, key);
        Assert.Equal(PaymentStatus.AwaitingPayment, checkout.PaymentStatus);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_webhook", checkout.CheckoutUrl);
        Assert.Equal(checkout.OrderId.ToString(CultureInfo.InvariantCulture), provider.OrderReference);
        Assert.Equal(key.ToString("D"), provider.CheckoutKey);
        Assert.Equal("1235", provider.UnitAmount);
        Assert.Equal("eur", provider.Currency);
        Assert.Equal($"checkout-{key:N}-{checkout.OrderId}", provider.IdempotencyKey);
        Assert.Equal(0, await ReadStockAsync(app));

        provider.Status = paid ? "complete" : "expired";
        provider.PaymentStatus = paid ? "paid" : "unpaid";
        using var forged = await SendEventAsync(anonymous, eventType, "whsec_wrong_signature");
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal(0, provider.SessionReads);
        Assert.Equal(PaymentStatus.AwaitingPayment, (await ReadOrderAsync(owner, checkout.OrderId)).PaymentStatus);
        Assert.Equal(0, await ReadStockAsync(app));

        using var confirmed = await SendEventAsync(anonymous, eventType, TestApplication.StripeWebhookSecret);
        using var duplicate = await SendEventAsync(anonymous, eventType, TestApplication.StripeWebhookSecret);
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, duplicate.StatusCode);
        Assert.Equal(2, provider.SessionReads);
        var order = await ReadOrderAsync(owner, checkout.OrderId);
        Assert.Equal(paymentStatus, order.PaymentStatus);
        Assert.Equal(orderStatus, order.Status);
        Assert.Equal(stock, await ReadStockAsync(app));
    }

    [Fact]
    public async Task AVerifiedCompletionWithPaymentStillPendingDoesNotMarkTheOrderAsPaid()
    {
        var provider = new StripeApiStub { Status = "complete" };
        using var providerClient = new HttpClient(provider);
        await using var app = new TestApplication(enableStripe: true,
            stripeTransport: new SystemNetHttpClient(providerClient, maxNetworkRetries: 0));
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        using var anonymous = app.CreateClient();
        var checkout = await TestApplication.CreateCheckoutAsync(owner, Guid.NewGuid());

        using var completed = await SendEventAsync(anonymous, "checkout.session.completed", TestApplication.StripeWebhookSecret);

        Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
        Assert.Equal(1, provider.SessionReads);
        var pending = await ReadOrderAsync(owner, checkout.OrderId);
        Assert.Equal(PaymentStatus.AwaitingPayment, pending.PaymentStatus);
        Assert.Equal(OrderStatus.Pending, pending.Status);
        Assert.Equal(0, await ReadStockAsync(app));
    }

    private static async Task<HttpResponseMessage> SendEventAsync(HttpClient client, string eventType, string secret)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var body = JsonSerializer.Serialize(new
        {
            id = "evt_test_webhook",
            @object = "event",
            api_version = StripeConfiguration.ApiVersion,
            livemode = false,
            type = eventType,
            data = new { @object = new { @object = "checkout.session", id = StripeApiStub.SessionId } }
        });
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/checkout/stripe/webhook");
        request.Headers.Add("Stripe-Signature", $"t={timestamp},v1={Convert.ToHexString(signature).ToLowerInvariant()}");
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }

    private static async Task<OrderDto> ReadOrderAsync(HttpClient client, int orderId) =>
        Assert.IsType<OrderDto>(await client.GetFromJsonAsync<OrderDto>($"/api/orders/{orderId}"));

    private static async Task<int> ReadStockAsync(TestApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ProductContext>().Products
            .Where(product => product.Id == 1).Select(product => product.StockQuantity).SingleAsync();
    }

    private sealed class StripeApiStub : HttpMessageHandler
    {
        public const string SessionId = "cs_test_webhook";
        public string Status { get; set; } = "open";
        public string PaymentStatus { get; set; } = "unpaid";
        public string? OrderReference { get; private set; }
        public string? CheckoutKey { get; private set; }
        public string? UnitAmount { get; private set; }
        public string? Currency { get; private set; }
        public string? IdempotencyKey { get; private set; }
        public int SessionReads { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("https", request.RequestUri!.Scheme);
            Assert.Equal("api.stripe.com", request.RequestUri.Host);
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/v1/checkout/sessions", request.RequestUri.AbsolutePath);
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                OrderReference = form["client_reference_id"].ToString();
                CheckoutKey = form["metadata[checkout_key]"].ToString();
                UnitAmount = form["line_items[0][price_data][unit_amount]"].ToString();
                Currency = form["line_items[0][price_data][currency]"].ToString();
                IdempotencyKey = Assert.Single(request.Headers.GetValues("Idempotency-Key"));
            }
            else
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("/v1/checkout/sessions/" + SessionId, request.RequestUri.AbsolutePath);
                SessionReads++;
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    id = SessionId,
                    @object = "checkout.session",
                    mode = "payment",
                    status = Status,
                    payment_status = PaymentStatus,
                    amount_total = 1235,
                    currency = "eur",
                    livemode = false,
                    client_reference_id = OrderReference,
                    metadata = new { checkout_key = CheckoutKey },
                    url = "https://checkout.stripe.com/c/pay/" + SessionId
                })
            };
            response.Headers.Add("Request-Id", "req_test_webhook");
            return response;
        }
    }
}
