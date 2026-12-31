using Coral.Database.Models;
using Coral.Dto;
using Coral.Services.Sharing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Coral.Api;

/// <summary>An action that sends stored files: turning downloads off stops it while it runs.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class SharedDownloadAttribute : Attribute;

/// <summary>
/// Looks up the link of every visitor's request, also for each piece of audio, and hands it on as a request feature. A
/// request that is still running when the link is disabled is stopped.
/// </summary>
public class SharedLinkFilter(SharedLinkService links, SharedLinkCutoff cutoff) : IAsyncResourceFilter
{
    public const string Gone = "This shared album is no longer available.";

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var token = (string)http.GetRouteValue("token")!;
        var download = http.GetEndpoint()!.Metadata.GetMetadata<SharedDownloadAttribute>() != null;
        // Before the lookup: see SharedLinkCutoff
        await using var stop = cutoff.For(token, download).Register(http.Abort);
        if (await links.Find(token) is not { } link)
        {
            cutoff.Forget(token);
            context.Result = new NotFoundObjectResult(new ApiError(Gone));
            return;
        }
        http.Features.Set(link);
        await next();
    }
}
