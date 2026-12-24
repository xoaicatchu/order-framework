using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace WolverineApp.Application.Common.Models;

/// <summary>Non-generic view used by filters/middleware to complete the envelope.</summary>
public interface IApiResponse
{
    int StatusCode { get; set; }
    string? MessageCode { get; set; }
    string? Message { get; set; }
    string? Status { get; set; }
    string? TransactionId { get; set; }
}

/// <summary>
/// VNPT Tier-1 response envelope (skill vnpt-backend §3.2):
/// statusCode, messageCode, message, status (HTTP enum name UPPER_SNAKE), transactionId, data, messageFields, messageObjects.
/// statusCode/status/transactionId are completed by <c>ApiEnvelopeResultFilter</c> from the real HTTP status.
/// </summary>
[SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Factory methods keep controller call sites short.")]
public sealed class ApiResponse<T> : IApiResponse
{
    public const string SuccessCode = "API-00000";

    public int StatusCode { get; set; }
    public string? MessageCode { get; set; }
    public string? Message { get; set; }
    public string? Status { get; set; }
    public string? TransactionId { get; set; }
    public T? Data { get; set; }
    public IReadOnlyList<MessageField>? MessageFields { get; set; }
    public IReadOnlyList<MessageObject>? MessageObjects { get; set; }

    public static ApiResponse<T> Ok(T data, string? message = null) => new()
    {
        StatusCode = StatusCodes.Status200OK,
        MessageCode = SuccessCode,
        Message = message ?? "Thành công",
        Data = data
    };

    public static ApiResponse<T> Created(T data, string? message = null) => new()
    {
        StatusCode = StatusCodes.Status201Created,
        MessageCode = SuccessCode,
        Message = message ?? "Tạo mới thành công",
        Data = data
    };

    /// <summary>Error envelope. messageCode null → filled as API-00{http status} by the result filter.</summary>
    public static ApiResponse<T> Fail(string message, string? messageCode = null, IReadOnlyList<MessageField>? fields = null, T? data = default) => new()
    {
        MessageCode = messageCode,
        Message = message,
        MessageFields = fields,
        Data = data
    };
}

public sealed record MessageField(string FieldName, string MessageCode, string Message);

public sealed record MessageObject(string ObjectName, string MessageCode, string Message);

public static partial class ApiStatus
{
    /// <summary>HTTP status code → enum name in UPPER_SNAKE (404 → NOT_FOUND).</summary>
    public static string Name(int statusCode)
    {
        var name = Enum.IsDefined(typeof(HttpStatusCode), statusCode)
            ? ((HttpStatusCode)statusCode).ToString()
            : statusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return WordBoundary().Replace(name, "_").ToUpperInvariant();
    }

    /// <summary>Default framework message code for an HTTP status (API-00404, API-00500...).</summary>
    public static string DefaultCode(int statusCode) =>
        statusCode < 400 ? ApiResponse<object>.SuccessCode : $"API-00{statusCode}";

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex WordBoundary();
}
