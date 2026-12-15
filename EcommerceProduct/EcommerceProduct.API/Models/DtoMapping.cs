using EcommerceProduct.API.Entities;

namespace EcommerceProduct.API.Models;

internal static class DtoMapping
{
    public static UserDto ToDto(this User user) => new()
    {
        Id = user.Id,
        Username = user.Username,
        Email = user.Email,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Role = user.Role,
        IsActive = user.IsActive,
        CreatedAt = user.CreatedAt,
        LastLoginAt = user.LastLoginAt
    };

    public static User ToEntity(this UserRegistrationDto dto) => new()
    {
        Username = dto.Username,
        Email = dto.Email,
        FirstName = dto.FirstName,
        LastName = dto.LastName
    };

    public static CustomerDto ToDto(this Customer customer) => new()
    {
        Id = customer.Id,
        UserId = customer.UserId,
        FirstName = customer.User.FirstName,
        LastName = customer.User.LastName,
        Email = customer.User.Email,
        Username = customer.User.Username,
        CreatedDate = customer.User.CreatedAt,
        IsActive = customer.User.IsActive,
        PhoneNumber = customer.PhoneNumber,
        Address = customer.Address,
        City = customer.City,
        PostalCode = customer.PostalCode,
        Country = customer.Country,
        NumberOfOrders = customer.Orders.Count
    };

    public static Customer ToEntity(this CreateCustomerProfileDto dto) => new()
    {
        PhoneNumber = dto.PhoneNumber,
        Address = dto.Address,
        City = dto.City,
        PostalCode = dto.PostalCode,
        Country = dto.Country
    };

    public static OrderDto ToDto(this Order order) => new()
    {
        Id = order.Id,
        OrderNumber = order.OrderNumber,
        OrderDate = order.OrderDate,
        TotalAmount = order.TotalAmount,
        Status = order.Status,
        PaymentStatus = order.Payment?.Status,
        IsSimulatedPayment = order.Payment?.IsSimulated == true,
        Notes = order.Notes,
        ShippingAddress = order.ShippingAddress,
        CustomerId = order.CustomerId,
        CustomerName = order.Customer?.User is { } user ? $"{user.FirstName} {user.LastName}" : string.Empty,
        OrderItems = order.OrderItems.Select(item => new OrderItemDto
        {
            Id = item.Id,
            Quantity = item.Quantity,
            UnitPrice = item.UnitPrice,
            TotalPrice = item.TotalPrice,
            ProductId = item.ProductId,
            ProductName = item.Product?.Name ?? string.Empty
        }).ToList()
    };

    public static ProductCategoryDto ToDto(this ProductCategory category) => new()
    {
        Id = category.Id,
        Name = category.Name,
        Description = category.Description,
        IsActive = category.IsActive,
        CreatedDate = category.CreatedDate,
        NumberOfProducts = category.Products.Count
    };

    public static ProductCategory ToEntity(this ProductCategoryForCreationDto dto) =>
        new(dto.Name) { Description = dto.Description };

    public static Product ToEntity(this ProductForCreationDto dto) =>
        new(dto.Name, dto.Price, dto.StockQuantity, dto.CategoryId)
        {
            Description = dto.Description,
            SKU = dto.SKU,
            ImageUrl = dto.ImageUrl
        };

    public static ProductDto ToDto(this Product product) => new()
    {
        Id = product.Id,
        Name = product.Name,
        Description = product.Description,
        Price = product.Price,
        StockQuantity = product.StockQuantity,
        SKU = product.SKU,
        ImageUrl = product.ImageUrl,
        IsActive = product.IsActive,
        CreatedDate = product.CreatedDate,
        UpdatedDate = product.UpdatedDate,
        CategoryId = product.CategoryId,
        CategoryName = product.Category?.Name,
        NumberOfReviews = product.Reviews.Count(review => review.IsApproved),
        AverageRating = AverageRating(product)
    };

    public static ProductWithReviewsDto ToDtoWithReviews(this Product product) => new()
    {
        Id = product.Id,
        Name = product.Name,
        Description = product.Description,
        Price = product.Price,
        StockQuantity = product.StockQuantity,
        SKU = product.SKU,
        ImageUrl = product.ImageUrl,
        IsActive = product.IsActive,
        CreatedDate = product.CreatedDate,
        UpdatedDate = product.UpdatedDate,
        CategoryId = product.CategoryId,
        CategoryName = product.Category?.Name,
        Reviews = product.Reviews.Where(review => review.IsApproved).Select(review => review.ToDto()).ToList(),
        AverageRating = AverageRating(product)
    };

    public static ProductReviewDto ToDto(this ProductReview review) => new()
    {
        Id = review.Id,
        Rating = review.Rating,
        Comment = review.Comment,
        CustomerName = review.CustomerName,
        CreatedDate = review.CreatedDate,
        IsApproved = review.IsApproved,
        ProductId = review.ProductId,
        Product = review.Product?.ToDto()
    };

    private static double AverageRating(Product product) =>
        product.Reviews.Where(review => review.IsApproved)
            .Select(review => (double)review.Rating)
            .DefaultIfEmpty()
            .Average();
}
