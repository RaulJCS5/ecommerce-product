using System.ComponentModel.DataAnnotations;
using EcommerceProduct.API.Entities;

namespace EcommerceProduct.API.Models;

public sealed record AdminPage<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount)
{
    public AdminPage<TResult> Map<TResult>(Func<T, TResult> selector) =>
        new(Items.Select(selector).ToList(), PageNumber, PageSize, TotalCount);
}

public class AdminPageQuery
{
    [StringLength(100)]
    public string? Search { get; set; }

    [Range(1, 1_000_000)]
    public int PageNumber { get; set; } = 1;

    [Range(1, 50)]
    public int PageSize { get; set; } = 10;

    public string? SearchTerm => string.IsNullOrWhiteSpace(Search) ? null : Search.Trim().ToLowerInvariant();
}

public sealed class AdminUserQuery : AdminPageQuery
{
    [RegularExpression("Admin|User")]
    public string? Role { get; set; }

    public bool? IsActive { get; set; }
}

public sealed class AdminProductQuery : AdminPageQuery
{
    public bool? IsActive { get; set; }
}

public sealed class AdminOrderQuery : AdminPageQuery
{
    [EnumDataType(typeof(OrderStatus))]
    public OrderStatus? Status { get; set; }

    [Range(1, int.MaxValue)]
    public int? CustomerId { get; set; }
}

public sealed class AdminAccountUpdate
{
    [Required, EmailAddress, StringLength(100)]
    public string Email { get; set; } = string.Empty;

    [StringLength(50)]
    public string? FirstName { get; set; }

    [StringLength(50)]
    public string? LastName { get; set; }
}

public sealed class AdminAccountStatus
{
    [Required]
    public bool? IsActive { get; set; }
}

public sealed class ChangeLocalPassword
{
    [Required, StringLength(100)]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 12)]
    public string NewPassword { get; set; } = string.Empty;
}

public sealed record AdminUserDetails(UserDto User, CustomerDto? Customer);
public sealed record AdminPasswordReset(string Password);
