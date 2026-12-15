using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace EcommerceProduct.API.Tests;

public class StoreBrowserTests
{
    [Fact]
    [Trait("Category", "Browser")]
    public async Task CustomerCanAddAProductAndOpenHostedCheckout()
    {
        await using var app = new TestApplication(useTestAuthentication: false, enableStripe: true,
            checkoutGateway: new TestCheckoutGateway());
        app.UseKestrel(0);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.RouteAsync("https://checkout.stripe.com/**", route => route.FulfillAsync(new()
        {
            Status = 200, ContentType = "text/plain", Body = "Stripe Checkout de teste"
        }));
        await page.GotoAsync(client.BaseAddress!.AbsoluteUri);
        await LoginAsync(page, "owner");

        var product = page.Locator(".product").Filter(new()
        {
            Has = page.GetByRole(AriaRole.Heading, new() { Name = "Available", Exact = true })
        });
        await product.GetByRole(AriaRole.Button, new() { Name = "Adicionar" }).ClickAsync();
        await page.Locator("#checkout").GetByLabel("Morada de entrega").FillAsync("Rua de teste");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ir para pagamento" }).ClickAsync();

        await Expect(page).ToHaveURLAsync("https://checkout.stripe.com/test");
        await Expect(page.GetByText("Stripe Checkout de teste")).ToBeVisibleAsync();
    }

    [Fact]
    [Trait("Category", "Browser")]
    public async Task AdministratorCanChangeProductStock()
    {
        await using var app = new TestApplication(useTestAuthentication: false);
        app.UseKestrel(0);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
        await page.GotoAsync(client.BaseAddress!.AbsoluteUri);
        await LoginAsync(page, "admin");

        await page.GetByRole(AriaRole.Button, new() { Name = "Editar Available", Exact = true }).ClickAsync();
        await page.GetByLabel("Stock", new() { Exact = true }).FillAsync("5");
        await page.GetByRole(AriaRole.Button, new() { Name = "Guardar produto" }).ClickAsync();

        await Expect(page.Locator("#admin-products").GetByText("Stock: 5", new() { Exact = false })).ToBeVisibleAsync();
    }

    [Fact]
    [Trait("Category", "Browser")]
    public async Task AdministratorCanAdjustStockAndReadItsHistory()
    {
        await using var app = new TestApplication(useTestAuthentication: false);
        app.UseKestrel(0);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(client.BaseAddress!.AbsoluteUri);
        await LoginAsync(page, "admin");

        await page.GetByRole(AriaRole.Button, new() { Name = "Histórico de Available", Exact = true }).ClickAsync();
        var history = page.GetByRole(AriaRole.Dialog, new() { Name = "Histórico de stock — Available" });
        await Expect(history.GetByText("Nenhum movimento encontrado.")).ToBeVisibleAsync();
        await history.Locator("#admin-stock-adjustment summary").ClickAsync();
        await history.GetByLabel("Novo stock").FillAsync("6");
        await history.GetByLabel("Nota do ajuste").FillAsync("Contagem de teste");
        await history.GetByRole(AriaRole.Button, new() { Name = "Guardar ajuste" }).ClickAsync();

        await Expect(history.GetByText("Stock atualizado.")).ToBeVisibleAsync();
        await Expect(history.Locator("#admin-stock-current")).ToHaveTextAsync("6");
        var movement = history.GetByRole(AriaRole.Row).Filter(new() { HasText = "Contagem de teste" });
        await Expect(movement.GetByRole(AriaRole.Cell, new() { Name = "+5", Exact = true })).ToBeVisibleAsync();
        await Expect(movement.GetByRole(AriaRole.Cell, new() { Name = "admin", Exact = true })).ToBeVisibleAsync();
    }

    [Theory]
    [Trait("Category", "Browser")]
    [InlineData("Aprovar pagamento", "Em preparação · Pago", "Esgotado")]
    [InlineData("Expirar sessão", "Cancelada · Sessão expirada", "Adicionar")]
    public async Task CustomerCanRetryADeclinedSimulatedPaymentAndSeeTheFinalOrderAndStock(
        string resultButton, string expectedOrder, string expectedStockButton)
    {
        await using var app = new TestApplication(useTestAuthentication: false);
        app.UseKestrel(0);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(client.BaseAddress!.AbsoluteUri);
        await LoginAsync(page, "owner");

        var product = page.Locator(".product").Filter(new()
        {
            Has = page.GetByRole(AriaRole.Heading, new() { Name = "Available", Exact = true })
        });
        await product.GetByRole(AriaRole.Button, new() { Name = "Adicionar" }).ClickAsync();
        await page.Locator("#checkout").GetByLabel("Morada de entrega").FillAsync("Rua de teste");
        await page.GetByRole(AriaRole.Button, new() { Name = "Simular pagamento" }).ClickAsync();
        var simulator = page.GetByRole(AriaRole.Dialog, new() { Name = "Pagamento de teste" });
        await Expect(simulator.GetByText("12,35 €")).ToBeVisibleAsync();
        await simulator.GetByRole(AriaRole.Button, new() { Name = "Recusar pagamento" }).ClickAsync();
        await Expect(simulator.GetByText("Pagamento recusado.", new() { Exact = false })).ToBeVisibleAsync();
        await simulator.GetByRole(AriaRole.Button, new() { Name = resultButton }).ClickAsync();

        await Expect(simulator).ToBeHiddenAsync();
        await Expect(page.Locator("#order-list").GetByText(expectedOrder, new() { Exact = false })).ToBeVisibleAsync();
        await Expect(product.GetByRole(AriaRole.Button, new() { Name = expectedStockButton })).ToBeVisibleAsync();
    }

    [Fact]
    [Trait("Category", "Browser")]
    public async Task AdministratorCanCreateProductsAndOpenAUserProfile()
    {
        await using var app = new TestApplication(useTestAuthentication: false);
        app.UseKestrel(0);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(client.BaseAddress!.AbsoluteUri);
        await LoginAsync(page, "admin");

        var products = page.Locator("#product-form");
        await products.GetByLabel("Categoria").SelectOptionAsync("1");
        await products.GetByLabel("Nome", new() { Exact = true }).FillAsync("Caderno de teste");
        await products.GetByLabel("Preço (€)").FillAsync("3.5");
        await products.GetByLabel("Stock", new() { Exact = true }).FillAsync("7");
        await products.GetByRole(AriaRole.Button, new() { Name = "Criar produto" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Editar Caderno de teste" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Utilizadores e perfis" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Gerir owner", Exact = true }).ClickAsync();
        var account = page.GetByRole(AriaRole.Dialog, new() { Name = "owner" });
        await Expect(account.GetByRole(AriaRole.Heading, new() { Name = "Perfil de cliente" })).ToBeVisibleAsync();
        await account.GetByLabel("Cidade").FillAsync("Ponta Delgada");
        await account.GetByRole(AriaRole.Button, new() { Name = "Guardar perfil", Exact = true }).ClickAsync();
        await Expect(account.GetByText("Perfil guardado.")).ToBeVisibleAsync();
        page.Dialog += async (_, confirmation) => await confirmation.AcceptAsync();
        await account.GetByRole(AriaRole.Button, new() { Name = "Redefinir palavra-passe", Exact = true }).ClickAsync();
        await Expect(account.Locator("#admin-generated-password")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^[A-F0-9]{36}$"));
    }

    private static async Task LoginAsync(IPage page, string username)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Conta", Exact = true }).ClickAsync();
        var login = page.Locator("#login");
        await login.GetByLabel("Utilizador", new() { Exact = true }).FillAsync(username);
        await login.GetByLabel("Palavra-passe", new() { Exact = true }).FillAsync(TestApplication.Password);
        await login.GetByRole(AriaRole.Button, new() { Name = "Entrar", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Terminar sessão" })).ToBeVisibleAsync();
    }
}
