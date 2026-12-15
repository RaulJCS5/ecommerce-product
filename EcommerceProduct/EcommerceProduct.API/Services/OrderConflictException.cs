namespace EcommerceProduct.API.Services;

public sealed class OrderConflictException(string message) : Exception(message);
