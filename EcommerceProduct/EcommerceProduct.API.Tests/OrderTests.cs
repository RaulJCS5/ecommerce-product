using System.Net;
using System.Net.Http.Json;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EcommerceProduct.API.Tests;

public class OrderTests
{
    [Fact]
    public async Task CreatingAnOrderDebitsStockAndStoresServerPrices()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);

        using var response = await owner.PostAsJsonAsync("/api/orders", Order((1, 1)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = Assert.IsType<OrderDto>(await response.Content.ReadFromJsonAsync<OrderDto>());
        Assert.Equal(12.35m, result.TotalAmount);
        Assert.Equal(12.35m, Assert.Single(result.OrderItems).UnitPrice);
        Assert.Equal((0, 1), await InventoryAsync(app));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public async Task InsufficientStockRollsBackTheWholeOrder(int secondProduct, int secondQuantity)
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        using var response = await owner.PostAsJsonAsync("/api/orders", Order((1, 1), (secondProduct, secondQuantity)));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal((1, 0), await InventoryAsync(app));
    }

    [Fact]
    public async Task EmptyOrderIsRejected()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        using var response = await owner.PostAsJsonAsync("/api/orders", Order());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal((1, 0), await InventoryAsync(app));
    }

    [Fact]
    public async Task DuplicateLinesAreCombinedWhenStockIsSufficient()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        await db.Products.Where(product => product.Id == 1)
            .ExecuteUpdateAsync(setters => setters.SetProperty(product => product.StockQuantity, 3));
        using var owner = app.CreateUserClient(1);
        using var response = await owner.PostAsJsonAsync("/api/orders", Order((1, 1), (1, 2)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = Assert.IsType<OrderDto>(await response.Content.ReadFromJsonAsync<OrderDto>());
        Assert.Equal(3, Assert.Single(order.OrderItems).Quantity);
        Assert.Equal(37.05m, order.TotalAmount);
        Assert.Equal((0, 1), await InventoryAsync(app));
    }

    [Fact]
    public async Task OnlyOneOfTwoConcurrentCustomersGetsTheLastUnit()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var first = app.CreateUserClient(1);
        using var second = app.CreateUserClient(2);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<HttpResponseMessage> BuyAsync(HttpClient client)
        {
            await start.Task;
            return await client.PostAsJsonAsync("/api/orders", Order((1, 1)));
        }

        var firstRequest = BuyAsync(first);
        var secondRequest = BuyAsync(second);
        start.SetResult();
        await Task.WhenAll(firstRequest, secondRequest);
        using var firstResponse = await firstRequest;
        using var secondResponse = await secondRequest;
        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
            new[] { firstResponse.StatusCode, secondResponse.StatusCode }.Order());
        Assert.Equal((0, 1), await InventoryAsync(app));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        var movement = await db.StockMovements.SingleAsync();
        Assert.Equal(StockMovementReason.Order, movement.Reason);
        Assert.Equal(1, movement.StockBefore);
        Assert.Equal(0, movement.StockAfter);
        Assert.Equal(firstResponse.StatusCode == HttpStatusCode.Created ? 1 : 2, movement.ActorUserId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingTwiceRestoresStockOnlyOnce(bool useAdminEndpoint)
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var owner = app.CreateUserClient(1);
        using var admin = app.CreateUserClient(3);
        using var created = await owner.PostAsJsonAsync("/api/orders", Order((1, 1)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = Assert.IsType<OrderDto>(await created.Content.ReadFromJsonAsync<OrderDto>());

        using var cancelled = useAdminEndpoint
            ? await admin.PatchAsJsonAsync($"/api/admin/orders/{order.Id}/status", OrderStatus.Cancelled)
            : await owner.PatchAsync($"/api/orders/{order.Id}/cancel", null);
        using var repeated = await owner.PatchAsync($"/api/orders/{order.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        Assert.Equal((1, 1), await InventoryAsync(app));
        var persisted = await owner.GetFromJsonAsync<OrderDto>($"/api/orders/{order.Id}");
        Assert.Equal(OrderStatus.Cancelled, persisted!.Status);
    }

    [Fact]
    public async Task LegacyOrderCanBeCancelledWithoutIncreasingStock()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        var legacy = new Order("ORD-LEGACY", 1);
        legacy.OrderItems.Add(new OrderItem(1, 12.35m, 0, 1));
        db.Orders.Add(legacy);
        await db.SaveChangesAsync();

        using var owner = app.CreateUserClient(1);
        using var cancelled = await owner.PatchAsync($"/api/orders/{legacy.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Equal((1, 1), await InventoryAsync(app));
    }

    [Fact]
    public async Task OrderEndpointsProtectOwnershipAndShareStatusRules()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var anonymous = app.CreateClient();
        using var owner = app.CreateUserClient(1);
        using var other = app.CreateUserClient(2);
        using var admin = app.CreateUserClient(3);
        using var created = await owner.PostAsJsonAsync("/api/orders", Order((1, 1)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = Assert.IsType<OrderDto>(await created.Content.ReadFromJsonAsync<OrderDto>());
        var path = $"/api/orders/{order.Id}";
        var adminPath = $"/api/admin/orders/{order.Id}/status";

        using var unauthenticated = await anonymous.GetAsync(path);
        using var hidden = await other.GetAsync(path);
        using var hiddenCancel = await other.PatchAsync(path + "/cancel", null);
        using var forbidden = await other.PatchAsJsonAsync(adminPath, OrderStatus.Processing);
        using var skippedState = await admin.PatchAsJsonAsync(adminPath, OrderStatus.Shipped);
        using var processing = await admin.PutAsJsonAsync(path, new OrderForUpdateDto { Status = OrderStatus.Processing });
        using var shipped = await admin.PatchAsJsonAsync(adminPath, OrderStatus.Shipped);
        using var shippedCancel = await owner.PatchAsync(path + "/cancel", null);

        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hiddenCancel.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, skippedState.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, processing.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, shipped.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, shippedCancel.StatusCode);
        Assert.Equal((0, 1), await InventoryAsync(app));
    }

    private static OrderForCreationDto Order(params (int ProductId, int Quantity)[] items) => new()
    {
        OrderItems = items.Select(item => new OrderItemForCreationDto
        {
            ProductId = item.ProductId,
            Quantity = item.Quantity
        }).ToList()
    };

    private static async Task<(int Stock, int Orders)> InventoryAsync(TestApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        return (await db.Products.Where(product => product.Id == 1).Select(product => product.StockQuantity).SingleAsync(),
            await db.Orders.CountAsync());
    }
}
