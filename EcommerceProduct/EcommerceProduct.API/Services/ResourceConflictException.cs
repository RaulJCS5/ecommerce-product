namespace EcommerceProduct.API.Services;

public sealed class ResourceConflictException(string message) : Exception(message);
