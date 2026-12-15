using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Repository.Interface;
using Microsoft.EntityFrameworkCore;

namespace EcommerceProduct.API.Repository.Implementation;

public sealed class StockMovementRepository(ProductContext context) : IStockMovementRepository
{
    public void Add(StockMovement movement) => context.StockMovements.Add(movement);

    public Task<bool> HasMovementsAsync(int productId) =>
        context.StockMovements.AnyAsync(movement => movement.ProductId == productId);

    public Task<int?> GetCurrentStockAsync(int productId) =>
        context.Products.Where(product => product.Id == productId)
            .Select(product => (int?)product.StockQuantity).SingleOrDefaultAsync();

    public Task<StockHistorySummary?> GetSummaryAsync(int productId) =>
        context.Products.Where(product => product.Id == productId)
            .Select(product => new StockHistorySummary(product.Id, product.Name, product.StockQuantity,
                context.StockMovements.Where(movement => movement.ProductId == product.Id)
                    .OrderBy(movement => movement.Id).Select(movement => (int?)movement.StockBefore).FirstOrDefault()
                    ?? product.StockQuantity)).SingleOrDefaultAsync();

    public Task<AdminPage<StockMovement>> GetPageAsync(int productId, StockHistoryQuery page)
    {
        var movements = context.StockMovements.AsNoTracking().Include(movement => movement.ActorUser)
            .Where(movement => movement.ProductId == productId);
        if (page.Reason is { } reason)
            movements = movements.Where(movement => movement.Reason == reason);
        if (page.SearchTerm is { } term)
            movements = movements.Where(movement =>
                (movement.OrderNumber != null && movement.OrderNumber.ToLower().Contains(term)) ||
                (movement.ActorUser != null && movement.ActorUser.Username.ToLower().Contains(term)) ||
                (movement.Note != null && movement.Note.ToLower().Contains(term)));

        return movements.OrderByDescending(movement => movement.Id).ToAdminPageAsync(page);
    }
}
