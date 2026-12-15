using System.Globalization;
using EcommerceProduct.API.Entities;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace EcommerceProduct.API.Payments;

public sealed class StripeCheckoutSettings
{
    public string? SecretKey { get; set; }
    public string? WebhookSecret { get; set; }
    public string? ReturnBaseUrl { get; set; }

    public bool IsConfigured =>
        SecretKey is { } key && (key.StartsWith("sk_test_", StringComparison.Ordinal) ||
                                key.StartsWith("rk_test_", StringComparison.Ordinal)) &&
        WebhookSecret?.StartsWith("whsec_", StringComparison.Ordinal) == true &&
        Uri.TryCreate(ReturnBaseUrl, UriKind.Absolute, out var url) &&
        (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)) &&
        url.PathAndQuery == "/" && string.IsNullOrEmpty(url.Fragment) && string.IsNullOrEmpty(url.UserInfo);
}

public interface ICheckoutGateway
{
    Task<HostedCheckoutSession> CreateAsync(Order order, CancellationToken cancellationToken);
    Task<CheckoutConfirmation?> ReadConfirmationAsync(string body, string signature, CancellationToken cancellationToken);
}

public sealed record HostedCheckoutSession(string Id, string Url);

public sealed record CheckoutConfirmation(int OrderId, Guid RequestKey, string SessionId, string Currency,
    long AmountMinor, PaymentStatus Status);

public sealed class StripeCheckoutGateway(IOptions<StripeCheckoutSettings> options, IHttpClient? transport = null) : ICheckoutGateway
{
    private readonly StripeCheckoutSettings _settings = options.Value;

    public async Task<HostedCheckoutSession> CreateAsync(Order order, CancellationToken cancellationToken)
    {
        var client = new StripeClient(_settings.SecretKey!, httpClient: transport);
        var payment = order.Payment!;
        var baseUrl = _settings.ReturnBaseUrl!.TrimEnd('/');
        var session = await client.V1.Checkout.Sessions.CreateAsync(new SessionCreateOptions
        {
            Mode = "payment",
            ClientReferenceId = order.Id.ToString(CultureInfo.InvariantCulture),
            SuccessUrl = baseUrl + "/?checkout=returned",
            CancelUrl = baseUrl + "/?checkout=cancelled",
            ExpiresAt = DateTime.SpecifyKind(order.OrderDate, DateTimeKind.Utc).AddHours(1),
            Metadata = new Dictionary<string, string> { ["checkout_key"] = payment.RequestKey.ToString("D") },
            LineItems = order.OrderItems.OrderBy(item => item.ProductId).Select(item => new SessionLineItemOptions
            {
                Quantity = item.Quantity,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = payment.Currency,
                    UnitAmount = checked((long)(item.UnitPrice * 100)),
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = $"Product #{item.ProductId}"
                    }
                }
            }).ToList()
        }, new RequestOptions { IdempotencyKey = $"checkout-{payment.RequestKey:N}-{order.Id}" }, cancellationToken);

        if (!Uri.TryCreate(session.Url, UriKind.Absolute, out var redirect) ||
            redirect.Scheme != Uri.UriSchemeHttps || redirect.Host != "checkout.stripe.com")
            throw new InvalidOperationException("Stripe did not return a hosted sandbox URL.");
        if (session.Livemode)
            throw new InvalidOperationException("Stripe returned a live Checkout Session.");

        return new HostedCheckoutSession(session.Id, redirect.AbsoluteUri);
    }

    public async Task<CheckoutConfirmation?> ReadConfirmationAsync(string body, string signature, CancellationToken cancellationToken)
    {
        Event notification;
        try
        {
            notification = EventUtility.ConstructEvent(body, signature, _settings.WebhookSecret!);
        }
        catch (StripeException ex)
        {
            throw new InvalidCheckoutNotificationException(ex);
        }

        if (notification.Livemode)
            throw new InvalidCheckoutNotificationException();

        if (notification.Type is not ("checkout.session.completed" or "checkout.session.expired"
            or "checkout.session.async_payment_succeeded" or "checkout.session.async_payment_failed"))
            return null;

        if (notification.Data?.Object is not Session eventSession || string.IsNullOrWhiteSpace(eventSession.Id))
            throw new InvalidCheckoutNotificationException();

        var client = new StripeClient(_settings.SecretKey!, httpClient: transport);
        var session = await client.V1.Checkout.Sessions.GetAsync(eventSession.Id, cancellationToken: cancellationToken);
        if (session.Livemode || session.Mode != "payment" || session.AmountTotal is not long amount ||
            !int.TryParse(session.ClientReferenceId, out var orderId) ||
            session.Metadata == null || !session.Metadata.TryGetValue("checkout_key", out var key) ||
            !Guid.TryParse(key, out var requestKey))
            throw new InvalidCheckoutNotificationException();

        var status = session.PaymentStatus == "paid"
            ? PaymentStatus.Paid
            : session.Status == "expired" || notification.Type == "checkout.session.async_payment_failed"
                ? PaymentStatus.Expired
                : PaymentStatus.AwaitingPayment;

        return status == PaymentStatus.AwaitingPayment
            ? null
            : new CheckoutConfirmation(orderId, requestKey, session.Id, session.Currency, amount, status);
    }
}

public sealed class InvalidCheckoutNotificationException(Exception? cause = null)
    : Exception("The Checkout notification could not be verified.", cause);
