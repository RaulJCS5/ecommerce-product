using System.Security.Claims;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Services.Interface;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EcommerceProduct.API.Authentication;

internal static class JwtAuthentication
{
    public static void Configure(JwtBearerOptions options, IWebHostEnvironment environment, IConfiguration configuration)
    {
        if (environment.IsDevelopment())
        {
            ConfigureDevelopment(options, configuration);
            return;
        }

        var authority = configuration["Entra:Authority"];
        var audience = configuration["Entra:Audience"];
        var scope = configuration["Entra:Scope"];
        if (string.IsNullOrWhiteSpace(authority) && string.IsNullOrWhiteSpace(audience) && string.IsNullOrWhiteSpace(scope))
        {
            DisableTokens(options);
            return;
        }

        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(audience) || string.IsNullOrWhiteSpace(scope))
        {
            throw new InvalidOperationException("Set Entra:Authority (HTTPS), Entra:Audience and Entra:Scope together.");
        }

        options.Authority = authority;
        options.Audience = audience;
        options.RequireHttpsMetadata = true;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        options.Events.OnTokenValidated = context => ValidateExternalAccountAsync(context, scope);
    }

    private static async Task ValidateExternalAccountAsync(TokenValidatedContext context, string requiredScope)
    {
        var principal = context.Principal!;
        var issuer = context.SecurityToken.Issuer;
        var subject = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var scopes = principal.FindAll("scp").SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(subject) || !scopes.Contains(requiredScope, StringComparer.Ordinal))
        {
            context.Fail("An Entra user access token for this API is required.");
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<ProductContext>();
        var user = await db.ExternalIdentities.AsNoTracking()
            .Where(link => link.Issuer == issuer && link.Subject == subject)
            .Select(link => link.User)
            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
        if (user is not { IsActive: true })
        {
            context.Fail("The external identity has no active local account.");
            return;
        }

        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Name, user.Username),
                new(ClaimTypes.Role, user.Role)
            ], JwtBearerDefaults.AuthenticationScheme));
    }

    private static void ConfigureDevelopment(JwtBearerOptions options, IConfiguration configuration)
    {
        var key = configuration["Authentication:SecretForKey"];
        if (string.IsNullOrWhiteSpace(key))
        {
            DisableTokens(options);
            return;
        }

        var keyBytes = Convert.FromBase64String(key);
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = configuration["Authentication:Issuer"],
            ValidAudience = configuration["Authentication:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            RoleClaimType = "role_name",
            ClockSkew = TimeSpan.Zero
        };
        options.Events.OnTokenValidated = async context =>
        {
            var principal = context.Principal!;
            var jwt = (JsonWebToken)context.SecurityToken;
            if (jwt.ValidTo - jwt.ValidFrom > TimeSpan.FromHours(1) ||
                !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            {
                context.Fail("Invalid development token.");
                return;
            }

            var users = context.HttpContext.RequestServices.GetRequiredService<IUserService>();
            var user = await users.GetUserByIdAsync(userId);
            if (user is not { IsActive: true } || !principal.IsInRole(user.Role) ||
                !DevelopmentPasswordStamp.Matches(keyBytes, user.PasswordHash, principal.FindFirstValue(DevelopmentPasswordStamp.ClaimName)))
                context.Fail("The account, role or password has changed.");
        };
    }

    private static void DisableTokens(JwtBearerOptions options)
    {
        options.Events.OnMessageReceived = context =>
        {
            context.NoResult();
            return Task.CompletedTask;
        };
    }
}
