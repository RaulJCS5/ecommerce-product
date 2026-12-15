using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace EcommerceProduct.API.Tests;

public class EntraAuthenticationTests
{
    [Theory]
    [InlineData("owner", "access_as_user", "ecommerce-external-test", HttpStatusCode.Forbidden)]
    [InlineData("admin", "profile access_as_user", "ecommerce-external-test", HttpStatusCode.OK)]
    [InlineData("unlinked", "access_as_user", "ecommerce-external-test", HttpStatusCode.Unauthorized)]
    [InlineData("admin", "", "ecommerce-external-test", HttpStatusCode.Unauthorized)]
    [InlineData("admin", "access_as_user", "other-api", HttpStatusCode.Unauthorized)]
    public async Task ValidTokensUseLocalIdentityAndPermissions(string subject, string scopes, string audience, HttpStatusCode status)
    {
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key) { KeyId = "test-key" };
        var discovery = new OpenIdConnectConfiguration { Issuer = "https://tenant.ciamlogin.test/tenant/v2.0" };
        discovery.SigningKeys.Add(signingKey);
        await using var app = new TestApplication(useTestAuthentication: false, entraMetadata: discovery);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        var now = DateTime.UtcNow;
        var jwt = new JwtSecurityToken(discovery.Issuer, audience,
            [new Claim("sub", subject), new Claim("scp", scopes), new Claim("roles", "Admin")],
            now.AddMinutes(-1), now.AddMinutes(5), new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));

        using var response = await client.GetAsync("/api/orders");

        Assert.Equal(status, response.StatusCode);
    }

    [Fact]
    public async Task AnExpiredEntraTokenIsRejected()
    {
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key) { KeyId = "test-key" };
        var discovery = new OpenIdConnectConfiguration { Issuer = "https://tenant.ciamlogin.test/tenant/v2.0" };
        discovery.SigningKeys.Add(signingKey);
        await using var app = new TestApplication(useTestAuthentication: false, entraMetadata: discovery);
        await app.InitializeAsync();
        using var client = app.CreateClient();
        var now = DateTime.UtcNow;
        var jwt = new JwtSecurityToken(discovery.Issuer, TestApplication.EntraAudience,
            [new Claim("sub", "admin"), new Claim("scp", TestApplication.EntraScope)],
            now.AddMinutes(-10), now.AddMinutes(-5), new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        using var response = await client.GetAsync("/api/orders");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
