using System.Security.Claims;
using Coral.Dto;
using Coral.Dto.Integrations;
using Coral.Services.LastFm;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>The current user's Last.fm account. No answer has the session key.</summary>
[ApiController]
[Route("api/integrations/lastfm")]
[Authorize]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
public class LastFmController(LastFmAccounts accounts, LastFmClient client, LastFmKey key, ScrobbleQueue queue, TimeProvider time,
    ILogger<LastFmController> logger) : ControllerBase
{
    /// <summary>How long Coral waits for the user to allow it on Last.fm's page.</summary>
    public static readonly TimeSpan SignInTime = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    private Guid? UserId => Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;

    private UnauthorizedObjectResult NotSignedIn() => Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

    [HttpGet]
    [EndpointSummary("The current user's Last.fm connection.")]
    [EndpointDescription("Unavailable: this server has no Last.fm key, and apps hide Last.fm. Read it again every 2 seconds while Waiting.")]
    [ProducesResponseType<LastFmDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<LastFmDto>> LastFmStatus() =>
        UserId is { } user ? Ok(await accounts.Status(user, key.Exists)) : NotSignedIn();

    [HttpPost("connect")]
    [EndpointSummary("Starts connecting the current user to Last.fm.")]
    [EndpointDescription("Answers Last.fm's page. Open it for the user, who allows Coral there within 10 minutes. 409 without a Last.fm key, 424 when Last.fm can't be reached (never 502: apps read that as Coral being away).")]
    [ProducesResponseType<LastFmConnectDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiError>(StatusCodes.Status424FailedDependency)]
    public async Task<ActionResult<LastFmConnectDto>> ConnectLastFm(CancellationToken cancellationToken)
    {
        if (UserId is not { } user) return NotSignedIn();
        if (!key.Exists) return Conflict(new ApiError("This server has no Last.fm key."));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            var token = await client.GetToken(timeout.Token);
            queue.SignIns[user] = new LastFmSignIn(token, time.GetUtcNow() + SignInTime);
            queue.Wake();
            return Ok(new LastFmConnectDto { Url = client.PageFor(token) });
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested && (e is LastFmException || LastFmClient.NoAnswer(e)))
        {
            logger.LogWarning("Couldn't start connecting to Last.fm: {Error}", e.Message);
            return StatusCode(StatusCodes.Status424FailedDependency, new ApiError("Couldn’t reach Last.fm. Try again."));
        }
    }

    [HttpPost("recent-plays")]
    [EndpointSummary("Answers the offer to send the plays from before the connection.")]
    [EndpointDescription("send: true sends the plays of the last recentDays days. Either answer ends the offer. 409 when there is no offer.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> AnswerLastFmOffer([FromBody] LastFmRecentPlaysRequest request)
    {
        if (UserId is not { } user) return NotSignedIn();
        if (!await accounts.AnswerOffer(user, request.Send)) return Conflict(new ApiError("There are no plays to send."));
        queue.Wake();
        return NoContent();
    }

    [HttpDelete]
    [EndpointSummary("Stops waiting for Last.fm's page, or disconnects the account.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> DisconnectLastFm()
    {
        if (UserId is not { } user) return NotSignedIn();
        if (!queue.SignIns.TryRemove(user, out _)) await accounts.Disconnect(user);
        return NoContent();
    }
}
