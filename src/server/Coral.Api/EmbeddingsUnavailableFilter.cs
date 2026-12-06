using Coral.Dto;
using Coral.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Coral.Api;

/// <summary>
/// Recommendations while the embeddings database can't be used: 503 ApiError. Handled here, inside MVC, so the
/// exception never reaches the exception handler middleware, which would log each request as unhandled with a stack
/// trace. Health says why, and the cause is logged once at startup.
/// </summary>
public class EmbeddingsUnavailableFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not EmbeddingsUnavailableException unavailable)
            return;
        context.Result = new ObjectResult(new ApiError(unavailable.Message))
        {
            StatusCode = StatusCodes.Status503ServiceUnavailable,
        };
        context.ExceptionHandled = true;
    }
}
