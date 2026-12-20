using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using WolverineApp.Application.Common.Models;
using WolverineApp.Infrastructure.Web;

namespace WolverineApp.Api;

/// <summary>
/// Completes every <see cref="IApiResponse"/> returned by a controller: statusCode and status follow the
/// real HTTP status, transactionId comes from <see cref="TransactionIdMiddleware"/>.
/// </summary>
public sealed class ApiEnvelopeResultFilter : IAsyncResultFilter
{
    public Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is ObjectResult { Value: IApiResponse response } objectResult)
        {
            var statusCode = objectResult.StatusCode ?? StatusCodes.Status200OK;
            ApiEnvelopeWriter.Complete(response, context.HttpContext, statusCode);
        }

        return next();
    }
}
