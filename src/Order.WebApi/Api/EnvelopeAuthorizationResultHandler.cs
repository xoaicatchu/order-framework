using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Wolverine.Attributes;
using WolverineApp.Infrastructure.Web;

namespace WolverineApp.Api;

/// <summary>Writes 401/403 produced by the authorization middleware in the VNPT envelope.</summary>
/// <remarks>Not a Wolverine message handler: the "Handler" suffix would otherwise be picked up by handler discovery.</remarks>
[WolverineIgnore]
public sealed class EnvelopeAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Challenged)
        {
            await ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status401Unauthorized,
                "Thiếu hoặc sai access token.", "API-00401");
            return;
        }

        if (authorizeResult.Forbidden)
        {
            await ApiEnvelopeWriter.WriteAsync(context, StatusCodes.Status403Forbidden,
                "Bạn không có quyền thực hiện thao tác này.", "API-00403");
            return;
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
