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
    /// Adds an email to the waitlist. Idempotent — re-submitting an email already on the
    /// list also returns 202, so the response never reveals whether an email was present.
    /// </summary>
    /// <param name="request">Email plus optional source tag and country code.</param>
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
        await _mediator.Send(request, cancellationToken);
        return Accepted();
    }
}
