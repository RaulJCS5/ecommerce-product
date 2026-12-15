using System.Net;
using System.Net.Http.Json;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EcommerceProduct.API.Tests;

public class StockMovementTests
{
    [Fact]
    public async Task InitialStockAndEachActualAdministrativeAdjustmentAreRecorded()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var admin = app.CreateUserClient(3);
        using var customer = app.CreateUserClient(1);
        using var created = await admin.PostAsJsonAsync("/api/products", new ProductForCreationDto
        {
            Name = "Produto com histórico", Price = 3m, StockQuantity = 4, CategoryId = 1
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = Assert.IsType<ProductDto>(await created.Content.ReadFromJsonAsync<ProductDto>());
        var route = "/api/products/" + product.Id;
        using var adjusted = await admin.PatchAsJsonAsync(route + "/stock",
            new ProductStockUpdateDto { ExpectedStockQuantity = 4, StockQuantity = 6, Note = "Contagem de inventário" });
        using var stale = await admin.PatchAsJsonAsync(route + "/stock",
            new ProductStockUpdateDto { ExpectedStockQuantity = 4, StockQuantity = 9 });
        using var unchanged = await admin.PatchAsJsonAsync(route + "/stock",
            new ProductStockUpdateDto { ExpectedStockQuantity = 6, StockQuantity = 6 });
        using var partial = await admin.PatchAsJsonAsync(route, new ProductPartialUpdateDto { StockQuantity = 5 });
        using var full = await admin.PutAsJsonAsync(route, new ProductForUpdateDto
        {
            Name = product.Name, Price = product.Price, StockQuantity = 7, CategoryId = 1, IsActive = true
        });

        Assert.Equal(HttpStatusCode.NoContent, adjusted.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, unchanged.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, partial.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, full.StatusCode);
        using var forbidden = await customer.GetAsync(HistoryRoute(product.Id));
        using var deletion = await admin.DeleteAsync(route);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deletion.StatusCode);

        var history = await ReadHistoryAsync(admin, product.Id);
        Assert.Equal(0, history.Summary.OpeningBalance);
        Assert.Equal(7, history.Summary.CurrentStock);
        Assert.Equal(4, history.Movements.TotalCount);
        Assert.Equal(new[] { 2, -1, 2, 4 }, history.Movements.Items.Select(movement => movement.QuantityChanged));
        Assert.Equal(StockMovementReason.InitialStock, history.Movements.Items[^1].Reason);
        Assert.All(history.Movements.Items, movement =>
        {
            Assert.Equal(3, movement.ActorUserId);
            Assert.Equal("admin", movement.ActorUsername);
            Assert.Null(movement.OrderId);
        });

        var filtered = await admin.GetFromJsonAsync<StockHistoryDto>(HistoryRoute(product.Id) + "?reason=2&search=invent%C3%A1rio");
        Assert.Equal("Contagem de inventário", Assert.Single(filtered!.Movements.Items).Note);
        var paged = await admin.GetFromJsonAsync<StockHistoryDto>(HistoryRoute(product.Id) + "?pageNumber=2&pageSize=2");
        Assert.Equal(4, paged!.Movements.TotalCount);
        Assert.Equal(2, paged.Movements.Items.Count);
    }

    [Fact]
    public async Task PurchaseAndCancellationKeepTheOrderReferenceAndRecordTheActualActor()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var customer = app.CreateUserClient(1);
        using var admin = app.CreateUserClient(3);
        using var created = await customer.PostAsJsonAsync("/api/orders", OrderRequest(1));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = Assert.IsType<OrderDto>(await created.Content.ReadFromJsonAsync<OrderDto>());
        var status = $"/api/admin/orders/{order.Id}/status";
        using var cancelled = await admin.PatchAsJsonAsync(status, OrderStatus.Cancelled);
        using var repeated = await admin.PatchAsJsonAsync(status, OrderStatus.Cancelled);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);

        var history = await ReadHistoryAsync(admin, 1);
        Assert.Equal(1, history.Summary.OpeningBalance);
        Assert.Equal(1, history.Summary.CurrentStock);
        Assert.Collection(history.Movements.Items,
            restored => AssertMovement(restored, StockMovementReason.Cancellation, 0, 1, 3, order),
            debited => AssertMovement(debited, StockMovementReason.Order, 1, 0, 1, order));
    }

    [Fact]
    public async Task AnOrderThatFailsAfterTheFirstProductLeavesNoMovement()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var customer = app.CreateUserClient(1);
        using var admin = app.CreateUserClient(3);
        using var rejected = await customer.PostAsJsonAsync("/api/orders", OrderRequest(1, 2));
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);

        var history = await ReadHistoryAsync(admin, 1);
        Assert.Equal(1, history.Summary.CurrentStock);
        Assert.Equal(1, history.Summary.OpeningBalance);
        Assert.Empty(history.Movements.Items);
        await using var scope = app.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ProductContext>().Orders.AnyAsync());
    }

    [Fact]
    public async Task AFailedMovementWriteRollsBackTheStockAndOrder()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_test_stock_movement BEFORE INSERT ON StockMovements
            BEGIN
                SELECT RAISE(ABORT, 'Test movement write failure');
            END;
            """);

        using var customer = app.CreateUserClient(1);
        using var response = await customer.PostAsJsonAsync("/api/orders", OrderRequest(1));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(1, await db.Products.Where(product => product.Id == 1).Select(product => product.StockQuantity).SingleAsync());
        Assert.False(await db.Orders.AnyAsync());
        Assert.False(await db.StockMovements.AnyAsync());
    }

    [Fact]
    public async Task PurgingACancelledTestOrderPreservesItsMovements()
    {
        await using var app = new TestApplication(environmentName: "Development");
        await app.InitializeAsync();
        using var customer = app.CreateUserClient(1);
        using var admin = app.CreateUserClient(3);
        var checkout = await TestApplication.CreateCheckoutAsync(customer, Guid.NewGuid());
        var order = await customer.GetFromJsonAsync<OrderDto>($"/api/orders/{checkout.OrderId}");
        using var expired = await customer.PostAsJsonAsync($"/api/checkout/{checkout.OrderId}/simulate", new { outcome = "expired" });
        using var purged = await admin.DeleteAsync($"/api/admin/orders/{checkout.OrderId}");
        Assert.Equal(HttpStatusCode.OK, expired.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, purged.StatusCode);

        var history = await ReadHistoryAsync(admin, 1);
        Assert.Equal(2, history.Movements.TotalCount);
        Assert.Equal(1, history.Summary.CurrentStock);
        Assert.All(history.Movements.Items, movement =>
        {
            Assert.Null(movement.OrderId);
            Assert.Equal(order!.OrderNumber, movement.OrderNumber);
            Assert.Equal(1, movement.ActorUserId);
        });
    }

    private static string HistoryRoute(int productId) => $"/api/admin/products/{productId}/stock-movements";

    private static async Task<StockHistoryDto> ReadHistoryAsync(HttpClient client, int productId) =>
        Assert.IsType<StockHistoryDto>(await client.GetFromJsonAsync<StockHistoryDto>(HistoryRoute(productId)));

    private static OrderForCreationDto OrderRequest(params int[] products) => new()
    {
        OrderItems = products.Select(productId =>
            new OrderItemForCreationDto { ProductId = productId, Quantity = 1 }).ToList()
    };

    private static void AssertMovement(StockMovementDto movement, StockMovementReason reason, int before, int after,
        int actorUserId, OrderDto order)
    {
        Assert.Equal(reason, movement.Reason);
        Assert.Equal(before, movement.StockBefore);
        Assert.Equal(after, movement.StockAfter);
        Assert.Equal(after - before, movement.QuantityChanged);
        Assert.Equal(actorUserId, movement.ActorUserId);
        Assert.Equal(order.Id, movement.OrderId);
        Assert.Equal(order.OrderNumber, movement.OrderNumber);
    }
}
