namespace WolverineApp.Domain.Common.Exceptions;

/// <summary>
/// Base type for every exception that carries a registered, machine-readable message code.
/// The global exception handler maps each subtype to exactly one HTTP status (VNPT Tier-1 table 3.5).
/// </summary>
public abstract class CodedException : Exception
{
    protected CodedException(string messageCode, string message, object? contextData = null)
        : base(message)
    {
        MessageCode = messageCode;
        ContextData = contextData;
    }

    public string MessageCode { get; }

    public object? ContextData { get; }
}

/// <summary>Business rule violated (HTTP 422 + domain code).</summary>
public sealed class BusinessRuleException(string messageCode, string message, object? contextData = null)
    : CodedException(messageCode, message, contextData);

/// <summary>Resource does not exist or is not visible to the caller's tenant (HTTP 404).</summary>
public sealed class NotFoundException(string message, string messageCode = "API-00404")
    : CodedException(messageCode, message);

/// <summary>Duplicate or concurrent modification (HTTP 409).</summary>
public sealed class ConflictException(string message, string messageCode = "API-00409")
    : CodedException(messageCode, message);

/// <summary>Authenticated caller is not allowed to perform the action (HTTP 403).</summary>
public sealed class ForbiddenException(string message, string messageCode = "API-00403")
    : CodedException(messageCode, message);
