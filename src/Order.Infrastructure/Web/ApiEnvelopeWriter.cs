using System.Text.Json;
using System.Text.Json.Serialization;
using WolverineApp.Application.Common.Models;

namespace WolverineApp.Infrastructure.Web;

/// <summary>Writes the VNPT envelope for responses produced outside MVC (middleware, auth, rate limiter, status pages).</summary>
public static class ApiEnvelopeWriter
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static Task WriteAsync(
        HttpContext context,
        int statusCode,
        string message,
        string? messageCode = null,
        IReadOnlyList<MessageField>? fields = null,
        object? data = null)
    {
        if (context.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        var response = ApiResponse<object>.Fail(message, messageCode ?? ApiStatus.DefaultCode(statusCode), fields, data);
        Complete(response, context, statusCode);

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        return context.Response.WriteAsync(JsonSerializer.Serialize(response, JsonOptions), context.RequestAborted);
    }

    /// <summary>Fills statusCode/status/transactionId (and a default messageCode) from the real HTTP status.</summary>
    public static void Complete(IApiResponse response, HttpContext context, int statusCode)
    {
        response.StatusCode = statusCode;
        response.Status = ApiStatus.Name(statusCode);
        response.MessageCode ??= ApiStatus.DefaultCode(statusCode);
        response.TransactionId = context.GetTransactionId();
    }
}
