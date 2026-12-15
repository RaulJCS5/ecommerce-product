using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EcommerceProduct.API.Tests;

public class AdminManagementTests
{
    [Fact]
    public async Task AdminCanFindEditAndDeleteAUserAndProfileWithoutOrders()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var admin = app.CreateUserClient(3);
        using var customer = app.CreateUserClient(1);
        using var visitor = app.CreateClient();

        using var anonymous = await visitor.GetAsync("/api/admin/users/page");
        using var forbidden = await customer.GetAsync("/api/admin/users/2");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var users = await admin.GetFromJsonAsync<AdminPage<UserDto>>("/api/admin/users/page?search=OTHER&pageSize=1");
        Assert.Equal(1, users!.TotalCount);
        Assert.Equal("other", Assert.Single(users.Items).Username);
        var account = await admin.GetFromJsonAsync<AdminUserDetails>("/api/admin/users/2");
        Assert.Equal(2, account!.Customer!.Id);

        using var userEdited = await admin.PutAsJsonAsync("/api/admin/users/2",
            new AdminAccountUpdate { Email = "other-updated@example.test", FirstName = "Teste" });
        using var profileEdited = await admin.PutAsJsonAsync("/api/admin/customers/2",
            new CreateCustomerProfileDto { City = "Ponta Delgada", Address = "Rua de teste" });
        Assert.Equal(HttpStatusCode.NoContent, userEdited.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, profileEdited.StatusCode);
        var updated = await admin.GetFromJsonAsync<AdminUserDetails>("/api/admin/users/2");
        Assert.Equal("other-updated@example.test", updated!.User.Email);
        Assert.Equal("Ponta Delgada", updated.Customer!.City);

        using var deactivated = await admin.PatchAsJsonAsync("/api/admin/users/2/status", new { isActive = false });
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        var inactive = await admin.GetFromJsonAsync<AdminPage<UserDto>>("/api/admin/users/page?isActive=false");
        Assert.Equal(2, Assert.Single(inactive!.Items).Id);

        using var profileDeleted = await admin.DeleteAsync("/api/customers/2");
        Assert.Equal(HttpStatusCode.NoContent, profileDeleted.StatusCode);
        Assert.Null((await admin.GetFromJsonAsync<AdminUserDetails>("/api/admin/users/2"))!.Customer);
        using var accountDeleted = await admin.DeleteAsync("/api/admin/users/2");
        using var missing = await admin.GetAsync("/api/admin/users/2");
        Assert.Equal(HttpStatusCode.NoContent, accountDeleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task AdministratorsCannotRemoveTheirOwnAccess()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var admin = app.CreateUserClient(3);

        using var role = await admin.PatchAsJsonAsync("/api/admin/users/3/role", new { role = "User" });
        using var status = await admin.PatchAsJsonAsync("/api/admin/users/3/status", new { isActive = false });
        using var deletion = await admin.DeleteAsync("/api/admin/users/3");
        Assert.Equal(HttpStatusCode.Conflict, role.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, status.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deletion.StatusCode);
    }

    [Fact]
    public async Task ResetAndPasswordChangeInvalidateThePreviousLoginAndBearerToken()
    {
        await using var app = new TestApplication(useTestAuthentication: false);
        await app.InitializeAsync();
        using var admin = app.CreateClient();
        using var customer = app.CreateClient();
        await AuthenticateAsync(admin, "admin", TestApplication.Password);
        await AuthenticateAsync(customer, "owner", TestApplication.Password);

        using var reset = await admin.PostAsync("/api/admin/users/1/password/reset", null);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.True(reset.Headers.CacheControl?.NoStore == true);
        var generated = Assert.IsType<AdminPasswordReset>(await reset.Content.ReadFromJsonAsync<AdminPasswordReset>());
        using var invalidated = await customer.GetAsync("/api/orders/my-orders");
        using var oldLogin = await TryLoginAsync(customer, "owner", TestApplication.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidated.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

        await AuthenticateAsync(customer, "owner", generated.Password);
        using var changed = await customer.PostAsJsonAsync("/api/authentication/password/change", new ChangeLocalPassword
        {
            CurrentPassword = generated.Password,
            NewPassword = "Changed-Password-For-Test-41!"
        });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        using var invalidatedAgain = await customer.GetAsync("/api/orders/my-orders");
        Assert.Equal(HttpStatusCode.Unauthorized, invalidatedAgain.StatusCode);
        await AuthenticateAsync(customer, "owner", "Changed-Password-For-Test-41!");
    }

    [Fact]
    public async Task DevelopmentOnlyAdminOperationsAreUnavailableInProduction()
    {
        await using var app = new TestApplication(environmentName: "Production");
        await app.InitializeAsync();
        using var admin = app.CreateUserClient(3);
        using var reset = await admin.PostAsync("/api/admin/users/1/password/reset", null);
        using var deletion = await admin.DeleteAsync("/api/admin/orders/1");
        Assert.Equal(HttpStatusCode.NotFound, reset.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletion.StatusCode);
    }

    [Fact]
    public async Task AnOrderProtectsItsProductProfileAndUserFromCascadeDeletion()
    {
        await using var app = new TestApplication();
        await app.InitializeAsync();
        using var admin = app.CreateUserClient(3);
        using var owner = app.CreateUserClient(1);
        using var created = await owner.PostAsJsonAsync("/api/orders", new OrderForCreationDto
        {
            OrderItems = [new OrderItemForCreationDto { ProductId = 1, Quantity = 1 }]
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var product = await admin.DeleteAsync("/api/products/1");
        using var profile = await admin.DeleteAsync("/api/customers/1");
        using var account = await admin.DeleteAsync("/api/admin/users/1");
        using var legacy = await admin.DeleteAsync("/api/authentication/1");
        Assert.Equal(HttpStatusCode.Conflict, product.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, profile.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, account.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, legacy.StatusCode);
    }

    [Fact]
    public async Task AdminCanCancelAndRemoveAnUnpaidSimulatedOrderButCannotRemoveItWhilePending()
    {
        await using var app = new TestApplication(environmentName: "Development");
        await app.InitializeAsync();
        using var admin = app.CreateUserClient(3);
        using var owner = app.CreateUserClient(1);
        var checkout = await TestApplication.CreateCheckoutAsync(owner, Guid.NewGuid());
        var path = $"/api/admin/orders/{checkout.OrderId}";
        var pending = await admin.GetFromJsonAsync<AdminPage<OrderDto>>("/api/admin/orders/page?status=1&customerId=1");
        Assert.True(Assert.Single(pending!.Items).IsSimulatedPayment);
        using var pendingDeletion = await admin.DeleteAsync(path);
        using var cancelled = await admin.PatchAsJsonAsync(path + "/status", OrderStatus.Cancelled);
        Assert.Equal(HttpStatusCode.Conflict, pendingDeletion.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Equal(PaymentStatus.Expired, (await admin.GetFromJsonAsync<OrderDto>(path))!.PaymentStatus);

        using var deleted = await admin.DeleteAsync(path);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        Assert.False(await db.Orders.AnyAsync());
        Assert.Equal(1, await db.Products.Where(product => product.Id == 1).Select(product => product.StockQuantity).SingleAsync());
    }

    private static Task<HttpResponseMessage> TryLoginAsync(HttpClient client, string username, string password) =>
        client.PostAsJsonAsync("/api/authentication/login", new { username, password });

    private static async Task AuthenticateAsync(HttpClient client, string username, string password)
    {
        using var response = await TryLoginAsync(client, username, password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = Assert.IsType<AuthenticationResponse>(await response.Content.ReadFromJsonAsync<AuthenticationResponse>());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
    }
}
