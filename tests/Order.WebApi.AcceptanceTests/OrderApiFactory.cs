using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using Xunit;

namespace Order.WebApi.AcceptanceTests;

/// <summary>
/// Boots the real API against a real PostgreSQL 16 (Testcontainers): migrations are applied, demo
/// tenants/roles are seeded, requests go through the full middleware pipeline.
/// </summary>
public sealed class OrderApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Issuer = "order-framework-tests";
    public const string Audience = "order-framework-tests";
    private const string SigningKey = "acceptance-tests-only-signing-key-0123456789abcdef";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();

    static OrderApiFactory()
    {
        // Program ends with RunJasperFxCommands: let the test host start the app instead of the CLI runner.
        JasperFx.CommandLine.JasperFxEnvironment.AutoStartHost = true;
    }

    public async Task InitializeAsync() => await _postgres.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _postgres.GetConnectionString());
        builder.UseSetting("Database:Provider", "postgresql");
        builder.UseSetting("Database:AutoMigrate", "true");
        builder.UseSetting("Database:RequireExternalMigration", "false");
        builder.UseSetting("Database:SeedDemoData", "true");
        builder.UseSetting("Cache:RequireDistributedCache", "false");
        builder.UseSetting("Jwt:Authority", "");
        builder.UseSetting("Jwt:SecretKey", SigningKey);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:RequireHttpsMetadata", "false");
    }

    public HttpClient CreateClientFor(string? userId, string tenantId = "default-tenant")
    {
        var client = CreateClient();
        if (userId is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(userId, tenantId));
        }

        return client;
    }

    public static string CreateToken(string userId, string tenantId, DateTime? expires = null)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = expires ?? DateTime.UtcNow.AddMinutes(15),
            NotBefore = (expires ?? DateTime.UtcNow.AddMinutes(15)).AddMinutes(-30),
            Subject = new ClaimsIdentity([new Claim("sub", userId), new Claim("tenant_id", tenantId)]),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<OrderApiFactory>
{
    public const string Name = "order-api";
}
