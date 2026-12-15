using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Services;
using EcommerceProduct.API.Services.Implementation;
using EcommerceProduct.API.Services.Interface;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcommerceProduct.API.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = "MustBeAdmin")]
public sealed class AdminController(AdminOverviewService overview, IOrderService orders, IProductService products,
    IWebHostEnvironment environment, ILogger<AdminController> logger) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<AdminDashboardDto>> GetDashboard() =>
        Ok(await overview.GetDashboardAsync());

    [HttpGet("orders")]
    public async Task<ActionResult<IEnumerable<OrderDto>>> GetOrders([FromQuery] AdminOrderQuery query) =>
        Ok((await orders.GetAdminOrdersAsync(query)).Map(order => order.ToDto()).Items);

    [HttpGet("orders/page")]
    public async Task<ActionResult<AdminPage<OrderDto>>> GetOrderPage([FromQuery] AdminOrderQuery query) =>
        Ok((await orders.GetAdminOrdersAsync(query)).Map(order => order.ToDto()));

    [HttpGet("orders/{id:int}")]
    public async Task<ActionResult<OrderDto>> GetOrder(int id)
    {
        var order = await orders.GetOrderAsync(id, includeOrderItems: true);
        return order == null ? NotFound() : Ok(order.ToDto());
    }

    [HttpPatch("orders/{id:int}/status")]
    public async Task<IActionResult> UpdateOrderStatus(int id, [FromBody, EnumDataType(typeof(OrderStatus))] OrderStatus status)
    {
        try
        {
            var actorUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var updated = status == OrderStatus.Cancelled
                ? await orders.CancelOrderAsAdminAsync(id, actorUserId)
                : await orders.UpdateOrderAsync(id, new OrderForUpdateDto { Status = status }, actorUserId);
            if (!updated)
                return NotFound();

            logger.LogInformation("Admin {AdministratorId} set order {OrderId} to {Status}.",
                User.FindFirstValue(ClaimTypes.NameIdentifier), id, status);
            return NoContent();
        }
        catch (OrderConflictException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: ex.Message);
        }
    }

    [HttpDelete("orders/{id:int}")]
    public async Task<IActionResult> DeleteTestOrder(int id)
    {
        if (!environment.IsDevelopment())
            return NotFound();
        if (!await orders.DeleteCancelledTestOrderAsync(id))
            return NotFound();

        logger.LogInformation("Admin {AdministratorId} deleted cancelled test order {OrderId}.",
            User.FindFirstValue(ClaimTypes.NameIdentifier), id);
        return NoContent();
    }

    [HttpGet("products")]
    public async Task<ActionResult<IEnumerable<ProductDto>>> GetProducts() =>
        Ok((await products.GetProductsAsync()).Select(product => product.ToDto()));

    [HttpGet("products/page")]
    public async Task<ActionResult<AdminPage<ProductDto>>> GetProductPage([FromQuery] AdminProductQuery query) =>
        Ok((await products.GetAdminProductsAsync(query)).Map(product => product.ToDto()));

    [HttpGet("products/{id:int}/stock-movements")]
    public async Task<ActionResult<StockHistoryDto>> GetStockHistory(int id, [FromQuery] StockHistoryQuery query)
    {
        var history = await products.GetStockHistoryAsync(id, query);
        return history == null ? NotFound() : Ok(history);
    }

    [HttpGet("reviews/pending")]
    public async Task<ActionResult<IEnumerable<ProductReviewDto>>> GetPendingReviews() =>
        Ok((await overview.GetPendingReviewsAsync()).Select(review => review.ToDto()));

    [HttpPatch("reviews/bulk-approve")]
    public async Task<IActionResult> ModerateReviews(BulkReviewActionDto action)
    {
        await overview.ModerateReviewsAsync(action);
        return NoContent();
    }
}
