namespace EcommerceProduct.API.Entities;

public sealed class ExternalIdentity
{
    public string Issuer { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
}
