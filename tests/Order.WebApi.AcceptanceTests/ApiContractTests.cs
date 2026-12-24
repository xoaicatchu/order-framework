using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace Order.WebApi.AcceptanceTests;

/// <summary>
/// VNPT Tier-1 contract: envelope, transactionId, and every row of the exception mapping table (skill §3.5, §8).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ApiContractTests(OrderApiFactory factory)
{
    private const string Alice = "alice_manager";       // default-tenant, AdminDonVi (all Orders permissions)
    private const string Bob = "bob_operator";          // default-tenant, no Orders:Cancel
    private const string Charlie = "charlie_tenant_b";  // tenant-b

    [Fact]
    public async Task SuccessEnvelopeHasStandardFieldsAndTransactionIdMatchesHeader()
    {
        using var client = factory.CreateClientFor(Alice);

        var response = await client.GetAsync("/api/orders/list");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadAsync(response);
        body.GetProperty("statusCode").GetInt32().ShouldBe(200);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00000");
        body.GetProperty("status").GetString().ShouldBe("OK");
        AssertTransactionId(response, body);
    }

    [Fact]
    public async Task CreateReturns201AndStoresVndAmountsAbove100Million()
    {
        using var client = factory.CreateClientFor(Alice);

        var response = await client.PostAsJsonAsync("/api/orders/create", new
        {
            customerName = "Khách hàng lớn",
            customerEmail = "big@example.com",
            items = new[] { new { productName = "Máy chủ", sku = "SRV-01", quantity = 2, unitPrice = 90_000_000m } }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await ReadAsync(response);
        body.GetProperty("status").GetString().ShouldBe("CREATED");
        body.GetProperty("data").GetProperty("totalAmount").GetDecimal().ShouldBe(180_000_000m);
    }

    [Fact]
    public async Task MissingTokenReturns401Envelope()
    {
        using var client = factory.CreateClientFor(userId: null);

        var response = await client.GetAsync("/api/orders/list");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var body = await ReadAsync(response);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00401");
        body.GetProperty("status").GetString().ShouldBe("UNAUTHORIZED");
        AssertTransactionId(response, body);
    }

    [Fact]
    public async Task ExpiredTokenReturns401Envelope()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", OrderApiFactory.CreateToken(Alice, "default-tenant", DateTime.UtcNow.AddMinutes(-1)));

        var response = await client.GetAsync("/api/orders/list");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ReadAsync(response)).GetProperty("messageCode").GetString().ShouldBe("API-00401");
    }

    [Fact]
    public async Task EndpointsAreFailClosedExceptDeclaredProbes()
    {
        using var anonymous = factory.CreateClientFor(userId: null);

        (await anonymous.GetAsync("/health/live")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await anonymous.GetAsync("/health")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task MissingPermissionReturns403Envelope()
    {
        var orderId = await CreateOrderAsync(Alice);
        using var bob = factory.CreateClientFor(Bob);

        var response = await bob.DeleteAsync($"/api/orders/{orderId}/cancel?isConfirmed=true");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var body = await ReadAsync(response);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00403");
        body.GetProperty("status").GetString().ShouldBe("FORBIDDEN");
    }

    [Fact]
    public async Task UnknownOrderReturns404Envelope()
    {
        using var client = factory.CreateClientFor(Alice);

        var response = await client.GetAsync($"/api/orders/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var body = await ReadAsync(response);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00404");
        AssertTransactionId(response, body);
    }

    [Fact]
    public async Task OrderOfAnotherTenantIsInvisible()
    {
        var orderId = await CreateOrderAsync(Alice);
        using var charlie = factory.CreateClientFor(Charlie, "tenant-b");

        var response = await charlie.GetAsync($"/api/orders/{orderId}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task FieldValidationReturns400WithApi00422AndMessageFields()
    {
        using var client = factory.CreateClientFor(Alice);

        var response = await client.PostAsJsonAsync("/api/orders/create", new
        {
            customerName = "Khách",
            customerEmail = "khong-phai-email",
            items = Array.Empty<object>()
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await ReadAsync(response);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00422");
        var fields = body.GetProperty("messageFields").EnumerateArray().Select(f => f.GetProperty("fieldName").GetString()).ToList();
        fields.ShouldContain("customerEmail");
        fields.ShouldContain("items");
    }

    [Fact]
    public async Task MalformedJsonReturns400WithApi00400()
    {
        using var client = factory.CreateClientFor(Alice);

        var response = await client.PostAsync("/api/orders/create",
            new StringContent("{ \"customerName\": ", Encoding.UTF8, "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await ReadAsync(response);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00400");
        AssertTransactionId(response, body);
    }

    [Fact]
    public async Task BusinessRuleViolationReturns422WithDomainCode()
    {
        var orderId = await CreateOrderAsync(Alice);
        using var client = factory.CreateClientFor(Alice);

        var response = await client.PutAsJsonAsync($"/api/orders/{orderId}/status", new { status = "Delivered" });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var body = await ReadAsync(response);
        body.GetProperty("messageCode").GetString().ShouldBe("ORD-06001");
        body.GetProperty("status").GetString().ShouldBe("UNPROCESSABLE_ENTITY");
    }

    [Fact]
    public async Task CancelWithoutConfirmationReturns422WithContextData()
    {
        var orderId = await CreateOrderAsync(Alice);
        using var client = factory.CreateClientFor(Alice);

        var response = await client.DeleteAsync($"/api/orders/{orderId}/cancel");

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var body = await ReadAsync(response);
        body.GetProperty("messageCode").GetString().ShouldBe("ORD-06004");
        body.GetProperty("data").GetProperty("orderNumber").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task DuplicateRoleReturns409()
    {
        using var client = factory.CreateClientFor(Alice);
        var role = new { name = $"Role-{Guid.NewGuid():N}"[..20], description = "x", permissions = new[] { "Orders:Read" } };

        (await client.PostAsJsonAsync("/api/roles", role)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var response = await client.PostAsJsonAsync("/api/roles", role);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync(response)).GetProperty("messageCode").GetString().ShouldBe("ORD-CON001");
    }

    [Fact]
    public async Task UnknownRouteReturns404Envelope()
    {
        using var client = factory.CreateClientFor(Alice);

        var response = await client.GetAsync("/api/does-not-exist");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ReadAsync(response)).GetProperty("messageCode").GetString().ShouldBe("API-00404");
    }

    [Fact]
    public async Task PageSizeIsClampedTo100()
    {
        using var client = factory.CreateClientFor(Alice);

        var response = await client.GetAsync("/api/orders/list?pageSize=500");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadAsync(response)).GetProperty("data").GetProperty("pageSize").GetInt32().ShouldBe(100);
    }

    [Fact]
    public async Task ValidTransactionIdHeaderIsReusedAndInvalidOneIsReplaced()
    {
        using var client = factory.CreateClientFor(Alice);

        using var valid = new HttpRequestMessage(HttpMethod.Get, "/api/orders/list");
        valid.Headers.Add("X-Transaction-Id", "0194d6a2-7c3e-7b1a-9f00-3c5e2a1b4d6f");
        var reused = await client.SendAsync(valid);
        (await ReadAsync(reused)).GetProperty("transactionId").GetString().ShouldBe("0194d6a2-7c3e-7b1a-9f00-3c5e2a1b4d6f");

        foreach (var bad in new[] { "<script>injected</script>", Guid.NewGuid().ToString() /* v4, not v7 */ })
        {
            using var invalid = new HttpRequestMessage(HttpMethod.Get, "/api/orders/list");
            invalid.Headers.Add("X-Transaction-Id", bad);
            var replaced = await client.SendAsync(invalid);
            var body = await ReadAsync(replaced);
            body.GetProperty("transactionId").GetString().ShouldNotBe(bad);
            AssertTransactionId(replaced, body);
        }
    }

    [Fact]
    public async Task SecurityHeadersArePresent()
    {
        using var client = factory.CreateClientFor(userId: null);

        var response = await client.GetAsync("/health/live");

        response.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
        response.Headers.GetValues("X-Frame-Options").ShouldContain("DENY");
    }

    private async Task<Guid> CreateOrderAsync(string userId)
    {
        using var client = factory.CreateClientFor(userId);
        var response = await client.PostAsJsonAsync("/api/orders/create", new
        {
            customerName = "Khách test",
            customerEmail = "test@example.com",
            items = new[] { new { productName = "Sản phẩm", sku = "SKU-1", quantity = 1, unitPrice = 100_000m } }
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await ReadAsync(response)).GetProperty("data").GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static void AssertTransactionId(HttpResponseMessage response, JsonElement body)
    {
        var bodyId = body.GetProperty("transactionId").GetString();
        bodyId.ShouldNotBeNull();
        Guid.TryParseExact(bodyId, "D", out var parsed).ShouldBeTrue();
        parsed.Version.ShouldBe(7);
        response.Headers.GetValues("X-Transaction-Id").Single().ShouldBe(bodyId);
    }
}
