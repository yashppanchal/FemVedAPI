using FemVed.Application.Waitlist.Commands.JoinWaitlist;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FemVed.API.Controllers;

/// <summary>
/// Handles public "Join the waitlist" signups from the home page.
/// Base route: /api/v1/waitlist
/// </summary>
[ApiController]
[Route("api/v1/waitlist")]
public sealed class WaitlistController : ControllerBase
{
    private readonly IMediator _mediator;

    /// <summary>Initialises the controller with MediatR.</summary>
    /// <param name="mediator">MediatR dispatcher.</param>
    public WaitlistController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Adds an email to the waitlist. Requires a valid Cloudflare Turnstile token
    /// (<c>captchaToken</c>). Each email can join only once — an email already on the list
    /// returns 400 with <c>errors.email = ["This email is already on the waitlist."]</c>.
    /// </summary>
    /// <param name="request">Email, captcha token, plus optional source tag and country code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>202 Accepted on success.</returns>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("waitlist")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Join(
        [FromBody] JoinWaitlistCommand request,
        CancellationToken cancellationToken)
    {
        // Populate the client IP server-side (never trust the request body for this).
        // Forwarded headers are applied earlier in the pipeline, so this is the real
        // client IP behind Railway's edge proxy.
        request.RemoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();

        await _mediator.Send(request, cancellationToken);
        return Accepted();
    }
}
