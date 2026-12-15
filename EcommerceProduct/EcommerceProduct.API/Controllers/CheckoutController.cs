using System.Security.Claims;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Payments;
using EcommerceProduct.API.Services;
using EcommerceProduct.API.Services.Interface;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Stripe;

namespace EcommerceProduct.API.Controllers;

[ApiController]
[Authorize]
[Route("api/checkout")]
public sealed class CheckoutController(IOrderService orders, IUserService users, ICheckoutGateway gateway,
    CheckoutAvailability availability, ILogger<CheckoutController> logger) : ControllerBase
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(1);

    [HttpGet("{orderId:int}")]
    public async Task<ActionResult<CheckoutResponse>> GetCheckout(int orderId)
    {
        var order = await FindOwnedCheckoutAsync(orderId);
        if (order == null || (order.Payment!.IsSimulated && !availability.SimulatorEnabled))
            return NotFound();

        try
        {
            if (order.Payment.IsSimulated && order.Payment.Status == PaymentStatus.AwaitingPayment && SessionExpired(order))
                order = await SettleSimulationAsync(order, PaymentStatus.Expired);
            return Ok(ToResponse(order));
        }
        catch (OrderConflictException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: ex.Message);
        }
    }

    [HttpPost]
    public async Task<ActionResult<CheckoutResponse>> Start(
        [FromHeader(Name = "Idempotency-Key")] Guid requestKey, OrderForCreationDto request, CancellationToken cancellationToken)
    {
        if (!availability.Enabled)
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Checkout is unavailable.");

        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized();
        var user = await users.GetUserWithCustomerAsync(userId);
        if (user?.Customer == null)
            return BadRequest("Create a customer profile before starting checkout.");

        try
        {
            var order = await orders.PrepareCheckoutAsync(request, user.Customer.Id, requestKey, "eur",
                simulate: availability.SimulatorEnabled, actorUserId: userId);
            if (order.Payment!.Status != PaymentStatus.AwaitingPayment)
                return Ok(ToResponse(order));

            if (order.Payment.IsSimulated)
            {
                if (SessionExpired(order))
                    order = await SettleSimulationAsync(order, PaymentStatus.Expired);
                return Ok(ToResponse(order));
            }

            var age = DateTime.UtcNow - order.OrderDate;
            if (age >= SessionLifetime)
                throw new OrderConflictException("The Checkout Session has expired.");
            if (order.Payment.SessionUrl == null)
            {
                if (age >= TimeSpan.FromMinutes(25))
                    throw new OrderConflictException("This checkout could not be opened and requires reconciliation.");

                var session = await gateway.CreateAsync(order, cancellationToken);
                order = await orders.RecordCheckoutSessionAsync(order.Id, session.Id, session.Url);
            }

            return Ok(ToResponse(order));
        }
        catch (OrderConflictException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (StripeException ex)
        {
            logger.LogWarning("Stripe Checkout session creation failed with HTTP {Status}.", ex.HttpStatusCode);
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "Stripe Checkout is temporarily unavailable.");
        }
    }

    [HttpPost("{orderId:int}/simulate")]
    public async Task<ActionResult<CheckoutResponse>> Simulate(int orderId, SimulatedPaymentRequest request)
    {
        if (!availability.SimulatorEnabled)
            return NotFound();
        if (request.Outcome is not ("approved" or "declined" or "expired"))
            return BadRequest("Use approved, declined or expired as the simulated outcome.");

        var order = await FindOwnedCheckoutAsync(orderId);
        if (order?.Payment is not { IsSimulated: true } payment)
            return NotFound();
        if (payment.Status != PaymentStatus.AwaitingPayment)
            return Ok(ToResponse(order));

        try
        {
            if (SessionExpired(order) || request.Outcome == "expired")
                return Ok(ToResponse(await SettleSimulationAsync(order, PaymentStatus.Expired, order.Customer!.UserId)));
            if (request.Outcome == "declined")
                return Ok(ToResponse(order) with { Declined = true });
            return Ok(ToResponse(await SettleSimulationAsync(order, PaymentStatus.Paid, order.Customer!.UserId)));
        }
        catch (OrderConflictException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: ex.Message);
        }
    }

    [HttpPost("stripe/webhook")]
    [AllowAnonymous]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> StripeWebhook(CancellationToken cancellationToken)
    {
        if (!availability.StripeEnabled)
            return NotFound();

        try
        {
            using var reader = new StreamReader(Request.Body);
            var notification = await gateway.ReadConfirmationAsync(await reader.ReadToEndAsync(cancellationToken),
                Request.Headers["Stripe-Signature"].ToString(), cancellationToken);
            if (notification != null)
            {
                await orders.ApplyCheckoutResultAsync(notification.OrderId, notification.RequestKey,
                    notification.SessionId, notification.Currency, notification.AmountMinor, notification.Status);
            }
            return NoContent();
        }
        catch (InvalidCheckoutNotificationException)
        {
            return BadRequest();
        }
        catch (OrderConflictException)
        {
            logger.LogWarning("A verified Stripe notification did not match a checkout.");
            return Conflict();
        }
        catch (StripeException ex)
        {
            logger.LogWarning("Stripe Checkout session verification failed with HTTP {Status}.", ex.HttpStatusCode);
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    private async Task<Order?> FindOwnedCheckoutAsync(int orderId)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return null;

        var order = await orders.GetOrderAsync(orderId);
        return order?.Payment != null && order.Customer?.UserId == userId ? order : null;
    }

    private async Task<Order> SettleSimulationAsync(Order order, PaymentStatus status, int? actorUserId = null)
    {
        var payment = order.Payment!;
        await orders.ApplyCheckoutResultAsync(order.Id, payment.RequestKey, payment.SessionId!,
            payment.Currency, (long)(order.TotalAmount * 100), status, actorUserId);
        return (await orders.GetOrderAsync(order.Id))!;
    }

    private static bool SessionExpired(Order order) => DateTime.UtcNow - order.OrderDate >=
        (order.Payment!.IsSimulated ? CheckoutPayment.SimulationLifetime : SessionLifetime);

    private static CheckoutResponse ToResponse(Order order) => new(order.Id, order.Payment!.Status,
        order.Payment.Status == PaymentStatus.AwaitingPayment && !SessionExpired(order) ? order.Payment.SessionUrl : null,
        order.Payment.IsSimulated, order.TotalAmount);

    public sealed record CheckoutResponse(int OrderId, PaymentStatus PaymentStatus, string? CheckoutUrl, bool Simulated,
        decimal TotalAmount, bool Declined = false);

    public sealed record SimulatedPaymentRequest(string Outcome);
}
