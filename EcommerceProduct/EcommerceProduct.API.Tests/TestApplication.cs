using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using EcommerceProduct.API.Controllers;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Payments;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Xunit;

namespace EcommerceProduct.API.Tests;

internal sealed class TestApplication(bool useTestAuthentication = true, bool enableStripe = false,
    ICheckoutGateway? checkoutGateway = null, OpenIdConnectConfiguration? entraMetadata = null,
    Stripe.IHttpClient? stripeTransport = null, string? environmentName = null, bool? enableSimulator = null)
    : WebApplicationFactory<Program>
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ecommerce-tests-");
    internal static readonly string SigningKey = Convert.ToBase64String(
        System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    internal const string Password = "Browser-validation-password-42!";
    internal const string EntraAudience = "ecommerce-external-test";
    internal const string EntraScope = "access_as_user";
    internal const string StripeWebhookSecret = "whsec_synthetic";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environmentName ?? (useTestAuthentication || entraMetadata != null ? "Testing" : "Development"));
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Authentication:SecretForKey"] = SigningKey,
                ["Authentication:Issuer"] = "https://identity.test",
                ["Authentication:Audience"] = "ecommerce-api-test",
                ["Entra:Authority"] = entraMetadata?.Issuer,
                ["Entra:Audience"] = entraMetadata == null ? null : EntraAudience,
                ["Entra:Scope"] = entraMetadata == null ? null : EntraScope,
                ["Stripe:SecretKey"] = enableStripe ? "sk_test_never_sent" : null,
                ["Stripe:WebhookSecret"] = enableStripe ? StripeWebhookSecret : null,
                ["Stripe:ReturnBaseUrl"] = enableStripe ? "http://localhost" : null,
                ["Checkout:SimulatorEnabled"] = enableSimulator?.ToString()
            }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<ProductContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ProductContext>>();
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(_directory.FullName, "test.db"),
                Pooling = false
            }.ConnectionString;
            services.AddDbContext<ProductContext>(options => options.UseSqlite(connectionString));
            if (checkoutGateway != null)
                services.AddSingleton(checkoutGateway);
            if (stripeTransport != null)
                services.AddSingleton(stripeTransport);
            if (entraMetadata != null)
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(entraMetadata));
            }
            if (useTestAuthentication)
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultForbidScheme = TestAuthenticationHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                    TestAuthenticationHandler.SchemeName, _ => { });
            }
        });
    }

    public HttpClient CreateUserClient(int userId)
    {
        var client = CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("Test-User-Id", userId.ToString());
        return client;
    }

    public static async Task<CheckoutController.CheckoutResponse> CreateCheckoutAsync(HttpClient client, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/checkout");
        request.Headers.Add("Idempotency-Key", key.ToString("D"));
        request.Content = JsonContent.Create(new OrderForCreationDto
        {
            ShippingAddress = "Morada de teste",
            OrderItems = [new OrderItemForCreationDto { ProductId = 1, Quantity = 1 }]
        });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<CheckoutController.CheckoutResponse>(
            await response.Content.ReadFromJsonAsync<CheckoutController.CheckoutResponse>());
    }

    public async Task InitializeAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductContext>();
        await db.Database.EnsureCreatedAsync();
        var users = new User[]
        {
            new() { Id = 1, Username = "owner", Email = "owner@example.test", Customer = new Customer { Id = 1 } },
            new() { Id = 2, Username = "other", Email = "other@example.test", Customer = new Customer { Id = 2 } },
            new() { Id = 3, Username = "admin", Email = "admin@example.test", Role = "Admin" }
        };
        var hasher = new PasswordHasher<User>();
        foreach (var user in users)
            user.PasswordHash = hasher.HashPassword(user, Password);
        db.Users.AddRange(users);
        if (entraMetadata != null)
        {
            db.ExternalIdentities.AddRange(new ExternalIdentity { Issuer = entraMetadata.Issuer, Subject = "owner", UserId = 1 },
                new ExternalIdentity { Issuer = entraMetadata.Issuer, Subject = "admin", UserId = 3 });
        }
        db.ProductCategories.Add(new ProductCategory("Test category") { Id = 1 });
        db.Products.AddRange(
            new Product("Available", 12.35m, 1, 1) { Id = 1 },
            new Product("Unavailable", 20m, 0, 1) { Id = 2 });
        await db.SaveChangesAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _directory.Delete(recursive: true);
    }
}

internal sealed class TestAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!int.TryParse(Request.Headers["Test-User-Id"], out var id))
            return AuthenticateResult.NoResult();

        var db = Context.RequestServices.GetRequiredService<ProductContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(user => user.Id == id);
        var identity = new ClaimsIdentity(
            [new(ClaimTypes.NameIdentifier, id.ToString()), new(ClaimTypes.Role, user.Role)], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
