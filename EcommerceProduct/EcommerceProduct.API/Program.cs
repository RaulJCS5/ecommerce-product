using System.Security.Claims;
using EcommerceProduct.API.DbContexts;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Repository.Implementation;
using EcommerceProduct.API.Repository.Interface;
using EcommerceProduct.API.Services.Implementation;
using EcommerceProduct.API.Services.Interface;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog();

var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
if (environment == Environments.Development)
{
    builder.Host.UseSerilog(
        (context, loggerConfiguration) => loggerConfiguration
            .MinimumLevel.Debug()
            .WriteTo.Console());
}

// Add services to the container.

builder.Services.AddControllers()
    .AddNewtonsoftJson() // Add support for JSON format using Newtonsoft.Json (required for JSON Patch)
    .AddXmlDataContractSerializerFormatters(); // Add support for XML format.// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApi();

// Configure Swagger/OpenAPI
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "EcommerceProduct API",
        Version = "v1",
        Description = "A comprehensive ASP.NET Core Web API for e-commerce product management",
        Contact = new OpenApiContact
        {
            Name = "EcommerceProduct API Support",
            Email = "support@ecommerceproduct.com"
        }
    });

    // Add JWT Authentication to Swagger
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Enter the access token.",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT"
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });

    // Include XML comments if available
    var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }
});

// Configure Database
builder.Services.AddDbContext<ProductContext>(dbContextOptions =>
{
    dbContextOptions.UseSqlite(builder.Configuration.GetConnectionString("ProductDBConnectionString"));
});

// Register repository and services
builder.Services.AddScoped<IProductRepository, ProductRepository>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IProductReviewRepository, ProductReviewRepository>();
builder.Services.AddScoped<IProductReviewService, ProductReviewService>();
builder.Services.AddScoped<IProductCategoriesRepository, ProductCategoriesRepository>();
builder.Services.AddScoped<IProductCategoriesService, ProductCategoriesService>();

// Configure CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins("http://localhost:3000", "http://localhost:8080", "https://localhost:3000", "https://localhost:8080")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var developmentSigningKey = builder.Environment.IsDevelopment()
    ? builder.Configuration["Authentication:SecretForKey"]
    : null;

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        if (string.IsNullOrWhiteSpace(developmentSigningKey))
        {
            options.Events.OnMessageReceived = context =>
            {
                context.NoResult();
                return Task.CompletedTask;
            };
            return;
        }

        options.TokenValidationParameters = new()
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Authentication:Issuer"],
            ValidAudience = builder.Configuration["Authentication:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(developmentSigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            RoleClaimType = "role_name",
            ClockSkew = TimeSpan.Zero
        };
        options.Events.OnTokenValidated = async context =>
        {
            var principal = context.Principal!;
            var jwt = (Microsoft.IdentityModel.JsonWebTokens.JsonWebToken)context.SecurityToken;
            if (jwt.ValidTo - jwt.ValidFrom > TimeSpan.FromHours(1) ||
                !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            {
                context.Fail("Invalid development token.");
                return;
            }

            var users = context.HttpContext.RequestServices.GetRequiredService<IUserService>();
            var user = await users.GetUserByIdAsync(userId);
            if (user is not { IsActive: true } || !principal.IsInRole(user.Role))
            {
                context.Fail("The account or its role has changed.");
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    options.AddPolicy("MustBeAdmin", policy => policy.RequireAuthenticatedUser().RequireRole("Admin"));
    options.AddPolicy("OwnerOrAdmin", policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.IsInRole("Admin") ||
            context.Resource is int ownerId &&
            int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) &&
            userId == ownerId));
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "EcommerceProduct API v1");
        options.RoutePrefix = "swagger"; // Set Swagger UI at /swagger
        options.DocumentTitle = "EcommerceProduct API Documentation";
        options.DefaultModelsExpandDepth(-1); // Hide schemas section by default
        options.DisplayRequestDuration();
        options.EnableFilter();
        options.ShowExtensions();
        options.EnableDeepLinking();
    });
}

app.UseHttpsRedirection();

app.UseCors("AllowFrontend");

app.UseAuthentication();

app.UseAuthorization();

app.MapControllers();

app.Run();
