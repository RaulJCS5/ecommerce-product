using System.Security.Cryptography;
using System.Text;

namespace EcommerceProduct.API.Authentication;

internal static class DevelopmentPasswordStamp
{
    public const string ClaimName = "local_credential_stamp";

    public static string Compute(byte[] key, string passwordHash) =>
        Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(passwordHash)));

    public static bool Matches(byte[] key, string passwordHash, string? stamp) =>
        stamp is { Length: 64 } && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(stamp), Encoding.UTF8.GetBytes(Compute(key, passwordHash)));
}
