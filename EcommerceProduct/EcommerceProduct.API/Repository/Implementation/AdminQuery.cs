using EcommerceProduct.API.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceProduct.API.Repository.Implementation;

internal static class AdminQuery
{
    public static async Task<AdminPage<T>> ToAdminPageAsync<T>(this IOrderedQueryable<T> query, AdminPageQuery page)
    {
        var total = await query.CountAsync();
        var items = await query.Skip((page.PageNumber - 1) * page.PageSize).Take(page.PageSize).ToListAsync();
        return new AdminPage<T>(items, page.PageNumber, page.PageSize, total);
    }
}
