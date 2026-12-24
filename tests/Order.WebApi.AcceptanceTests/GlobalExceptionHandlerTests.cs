using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using WolverineApp.Infrastructure.Web;
using Xunit;

namespace Order.WebApi.AcceptanceTests;

/// <summary>Rows of the §3.5 table that cannot be triggered through public endpoints.</summary>
public sealed class GlobalExceptionHandlerTests
{
    [Fact]
    public async Task UnexpectedExceptionReturns500WithoutLeakingDetails()
    {
        var (status, body) = await InvokeAsync(new InvalidOperationException("Npgsql: password authentication failed for user admin"));

        status.ShouldBe(StatusCodes.Status500InternalServerError);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00500");
        body.GetProperty("status").GetString().ShouldBe("INTERNAL_SERVER_ERROR");
        body.GetRawText().ShouldNotContain("Npgsql");
        body.GetRawText().ShouldNotContain("password");
    }

    [Fact]
    public async Task ConcurrencyConflictReturns409()
    {
        var (status, body) = await InvokeAsync(new DbUpdateConcurrencyException("row version mismatch"));

        status.ShouldBe(StatusCodes.Status409Conflict);
        body.GetProperty("messageCode").GetString().ShouldBe("API-00409");
    }

    private static async Task<(int Status, JsonElement Body)> InvokeAsync(Exception exception)
    {
        var middleware = new GlobalExceptionHandlerMiddleware(_ => throw exception, NullLogger<GlobalExceptionHandlerMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return (context.Response.StatusCode, document.RootElement.Clone());
    }
}
