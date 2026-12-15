using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Services.Interface;
using Microsoft.EntityFrameworkCore;

namespace EcommerceProduct.API.DbContexts;

/// <summary>
/// Adds a repeatable catalog of development-only products. It never changes existing records.
/// </summary>
public sealed class DevelopmentDemoSeeder(
    ProductContext context,
    IProductCategoriesService categories,
    IProductService products,
    ILogger<DevelopmentDemoSeeder> logger)
{
    private static readonly DemoCategory[] DemoCategories =
    [
        new("Demonstração - Tecnologia", "Acessórios e equipamentos tecnológicos."),
        new("Demonstração - Casa", "Produtos de utilização diária para casa."),
        new("Demonstração - Moda", "Artigos de vestuário para experimentar o catálogo."),
        new("Demonstração - Desporto", "Equipamento e acessórios desportivos.")
    ];

    private static readonly DemoProduct[] DemoProducts =
    [
        new("DEMO-TEC-001", "Auscultadores Bluetooth", "Auscultadores sem fios com cancelamento de ruído.", 79.90m, 8, "Demonstração - Tecnologia"),
        new("DEMO-TEC-002", "Rato sem fios", "Rato ergonómico com ligação USB.", 24.50m, 1, "Demonstração - Tecnologia"),
        new("DEMO-TEC-003", "Teclado mecânico", "Teclado compacto com iluminação ajustável.", 89.00m, 0, "Demonstração - Tecnologia"),
        new("DEMO-TEC-004", "Coluna portátil", "Coluna Bluetooth resistente a salpicos.", 45.99m, 12, "Demonstração - Tecnologia"),
        new("DEMO-CAS-001", "Garrafa térmica", "Garrafa reutilizável de aço inoxidável.", 19.95m, 20, "Demonstração - Casa"),
        new("DEMO-CAS-002", "Candeeiro de secretária", "Candeeiro LED com intensidade regulável.", 34.90m, 4, "Demonstração - Casa"),
        new("DEMO-CAS-003", "Conjunto de chávenas", "Conjunto de quatro chávenas em cerâmica.", 27.50m, 6, "Demonstração - Casa"),
        new("DEMO-MOD-001", "T-shirt básica", "T-shirt de algodão, modelo unissexo.", 14.99m, 15, "Demonstração - Moda"),
        new("DEMO-MOD-002", "Mochila urbana", "Mochila com compartimento para computador portátil.", 49.90m, 3, "Demonstração - Moda"),
        new("DEMO-DES-001", "Tapete de exercício", "Tapete antiderrapante para exercício em casa.", 22.00m, 7, "Demonstração - Desporto"),
        new("DEMO-DES-002", "Banda elástica", "Banda de resistência para treino funcional.", 9.95m, 30, "Demonstração - Desporto"),
        new("DEMO-DES-003", "Bola de treino", "Bola de treino para exercícios de coordenação.", 18.75m, 1, "Demonstração - Desporto")
    ];

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var knownCategories = (await categories.GetAllCategoriesAsync())
            .ToDictionary(category => category.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var category in DemoCategories)
        {
            if (knownCategories.ContainsKey(category.Name))
                continue;

            var created = await categories.CreateCategoryAsync(new ProductCategoryForCreationDto
            {
                Name = category.Name,
                Description = category.Description
            });
            knownCategories.Add(created.Name, created);
        }

        var existingSkus = (await context.Products.AsNoTracking()
            .Where(product => product.SKU != null)
            .Select(product => product.SKU!)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = 0;
        foreach (var item in DemoProducts)
        {
            if (existingSkus.Contains(item.Sku))
                continue;

            var category = knownCategories[item.CategoryName];
            await products.CreateProductAsync(new Product(item.Name, item.Price, item.Stock, category.Id)
            {
                SKU = item.Sku,
                Description = item.Description
            });
            added++;
        }

        logger.LogInformation("Development demo catalog is ready. Added {ProductCount} products.", added);
    }

    private sealed record DemoCategory(string Name, string Description);
    private sealed record DemoProduct(string Sku, string Name, string Description, decimal Price, int Stock, string CategoryName);
}
