using IdGen;
using Serilog.Context;

namespace WolverineApp.Infrastructure.Web;

/// <summary>
/// VNPT §3.3: X-Transaction-Id is a Snowflake numeric string (16–19 digits).
/// A caller-supplied header is reused only when it has that exact shape; otherwise a new id is generated,
/// so clients cannot inject arbitrary values into the audit trail. Must run first in the pipeline.
/// </summary>
public sealed class TransactionIdMiddleware(RequestDelegate next, IIdGenerator<long> idGenerator)
{
    public const string HeaderName = "X-Transaction-Id";
    internal const string ItemKey = "TransactionId";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].FirstOrDefault();
        var transactionId = IsValid(incoming) ? incoming! : idGenerator.CreateId().ToString(System.Globalization.CultureInfo.InvariantCulture);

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

    public static bool IsValid(string? value) =>
        value is { Length: >= 16 and <= 19 } && value.All(char.IsAsciiDigit);
}

public static class TransactionIdHttpContextExtensions
{
    public static string GetTransactionId(this HttpContext context) =>
        context.Items.TryGetValue(TransactionIdMiddleware.ItemKey, out var value) && value is string id ? id : string.Empty;
}
