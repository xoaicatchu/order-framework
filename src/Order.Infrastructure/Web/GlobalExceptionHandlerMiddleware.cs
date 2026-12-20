using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WolverineApp.Application.Common.Models;
using WolverineApp.Domain.Common.Exceptions;

namespace WolverineApp.Infrastructure.Web;

/// <summary>
/// Single global exception handler (VNPT §3.5). Every row of the mapping table has an acceptance test.
/// Exception messages of unexpected errors are never returned to the client; details stay in the server log.
/// </summary>
public sealed class GlobalExceptionHandlerMiddleware(RequestDelegate next, ILogger<GlobalExceptionHandlerMiddleware> logger)
{
    private const string PostgresUniqueViolation = "23505";

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected: nothing to write.
        }
        catch (Exception ex)
        {
            await HandleAsync(context, ex);
        }
    }

    private Task HandleAsync(HttpContext context, Exception exception)
    {
        switch (exception)
        {
            case ValidationException validation:
                logger.LogWarning("Validation failed with {ErrorCount} errors", validation.Errors.Count());
                var fields = validation.Errors
                    .Select(e => new MessageField(ToCamelCase(e.PropertyName), "API-00422", e.ErrorMessage))
                    .ToList();
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status400BadRequest,
                    fields.FirstOrDefault()?.Message ?? "Dữ liệu không hợp lệ.", "API-00422", fields);

            case BusinessRuleException rule:
                logger.LogInformation("Business rule {MessageCode} rejected the request", rule.MessageCode);
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status422UnprocessableEntity,
                    rule.Message, rule.MessageCode, data: rule.ContextData);

            case NotFoundException notFound:
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status404NotFound, notFound.Message, notFound.MessageCode);

            case ConflictException conflict:
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status409Conflict, conflict.Message, conflict.MessageCode);

            case DbUpdateConcurrencyException:
                logger.LogWarning(exception, "Concurrent modification detected");
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status409Conflict,
                    "Dữ liệu đã bị thay đổi bởi yêu cầu khác. Vui lòng tải lại và thử lại.", "API-00409");

            case DbUpdateException { InnerException: PostgresException { SqlState: PostgresUniqueViolation } }:
                logger.LogWarning(exception, "Unique constraint violation");
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status409Conflict,
                    "Dữ liệu đã tồn tại.", "API-00409");

            case DbUpdateException { InnerException: PostgresException { SqlState: var state } } when state.StartsWith("23", StringComparison.Ordinal):
                logger.LogWarning(exception, "Database constraint violation {SqlState}", state);
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status400BadRequest,
                    "Dữ liệu vi phạm ràng buộc của hệ thống.", "API-00600");

            case ForbiddenException forbidden:
                logger.LogWarning("Forbidden: {MessageCode}", forbidden.MessageCode);
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status403Forbidden, forbidden.Message, forbidden.MessageCode);

            case UnauthorizedAccessException:
                logger.LogWarning("Access denied by a security check");
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status403Forbidden,
                    "Bạn không có quyền thực hiện thao tác này.", "API-00403");

            case BadHttpRequestException or JsonException:
                logger.LogWarning("Malformed request: {ExceptionType}", exception.GetType().Name);
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status400BadRequest,
                    "Yêu cầu không đúng định dạng.", "API-00400");

            default:
                logger.LogError(exception, "Unhandled server error");
                return ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status500InternalServerError,
                    "Đã có lỗi hệ thống xảy ra. Vui lòng thử lại sau.", "API-00500");
        }
    }

    private static string ToCamelCase(string propertyName) =>
        string.IsNullOrEmpty(propertyName) ? propertyName : char.ToLowerInvariant(propertyName[0]) + propertyName[1..];
}
