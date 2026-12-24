using Serilog.Context;

namespace WolverineApp.Infrastructure.Web;

/// <summary>
/// X-Transaction-Id is a UUIDv7 (RFC 9562), e.g. 0194d6a2-7c3e-7b1a-9f00-3c5e2a1b4d6f.
/// Time-ordered, generated without coordination (no worker id), and native in .NET 9+ via
/// <see cref="Guid.CreateVersion7()"/>. A caller-supplied header is reused only when it is a valid UUIDv7;
/// otherwise a new id is generated, so clients cannot inject arbitrary values into the logs.
/// Must run first in the pipeline.
/// </summary>
public sealed class TransactionIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Transaction-Id";
    internal const string ItemKey = "TransactionId";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].FirstOrDefault();
        var transactionId = IsValid(incoming) ? incoming!.ToLowerInvariant() : Guid.CreateVersion7().ToString();

        context.Items[ItemKey] = transactionId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = transactionId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("TransactionId", transactionId))
        {
            await next(context);
        }
    }

    /// <summary>Canonical 36-char form with version nibble 7.</summary>
    public static bool IsValid(string? value) =>
        value is { Length: 36 }
        && Guid.TryParseExact(value, "D", out var guid)
        && guid.Version == 7;
}

public static class TransactionIdHttpContextExtensions
{
    public static string GetTransactionId(this HttpContext context) =>
        context.Items.TryGetValue(TransactionIdMiddleware.ItemKey, out var value) && value is string id ? id : string.Empty;
}
