using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Repository.Interface;

namespace EcommerceProduct.API.Services.Implementation;

public sealed class AdminOverviewService(IProductRepository products, IUserRepository users)
{
    public async Task<AdminDashboardDto> GetDashboardAsync() => new()
    {
        TotalUsers = await users.GetTotalUsersCountAsync(),
        TotalCustomers = await products.GetTotalCustomersCountAsync(),
        TotalProducts = await products.GetTotalProductsCountAsync(),
        TotalOrders = await products.GetTotalOrdersCountAsync(),
        TotalRevenue = await products.GetTotalRevenueAsync(),
        PendingOrders = await products.GetPendingOrdersCountAsync(),
        LastUpdated = DateTime.UtcNow
    };

    public Task<IEnumerable<ProductReview>> GetPendingReviewsAsync() => products.GetPendingReviewsAsync();

    public async Task ModerateReviewsAsync(BulkReviewActionDto action)
    {
        foreach (var reviewId in action.ReviewIds.Distinct())
        {
            var review = await products.GetReviewByIdAsync(reviewId);
            if (review != null)
                review.IsApproved = action.Approve;
        }

        await products.SaveChangesAsync();
    }
}
