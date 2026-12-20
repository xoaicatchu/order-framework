namespace WolverineApp.Domain.Common.Exceptions;

/// <summary>
/// Registered domain message codes of the order service (prefix ORD).
/// Every code must be documented with vi/en text in docs/integration/error-codes.md.
/// </summary>
public static class OrderErrorCodes
{
    public const string InvalidStatusTransition = "ORD-06001";
    public const string OrderAlreadyCancelled = "ORD-06002";
    public const string OrderCannotBeCancelled = "ORD-06003";
    public const string ConfirmationRequired = "ORD-06004";
    public const string CannotReturnToPending = "ORD-06005";
    public const string UseCancelEndpoint = "ORD-06006";
    public const string SystemRoleImmutable = "ORD-06101";
    public const string UserNotTenantMember = "ORD-06102";
    public const string InvalidRoleOrPermission = "ORD-06103";
    public const string RootPermissionNotAllowed = "ORD-06104";
    public const string ReportTemplateInvalid = "ORD-06201";
    public const string ReportTooLarge = "ORD-06202";
    public const string ReportFormatUnsupported = "ORD-06203";
    public const string RoleNameDuplicated = "ORD-CON001";
}
