using System.Text.Json.Serialization;
using FemVed.Application.Interfaces;
using MediatR;

namespace FemVed.Application.Waitlist.Commands.JoinWaitlist;

/// <summary>
/// Adds an email address to the home-page waitlist. Each email can join only once:
/// submitting an email that is already on the list is rejected with a validation error.
/// Every submission must carry a valid bot-challenge token (<see cref="CaptchaToken"/>),
/// verified before the handler runs; the hidden <see cref="Website"/> honeypot must stay empty.
/// </summary>
/// <param name="Email">Email address to add.</param>
/// <param name="Source">Optional tag for where on the site the signup happened (e.g. <c>home-hero</c>).</param>
/// <param name="CountryCode">Optional client-detected country code (IN / GB / US).</param>
/// <param name="CaptchaToken">Cloudflare Turnstile token produced by the client-side widget.</param>
/// <param name="Website">
/// Honeypot field. Hidden from real users via CSS, so it is always empty on genuine
/// submissions. Any non-empty value indicates a bot and the submission is silently dropped.
/// </param>
public sealed record JoinWaitlistCommand(
    string Email,
    string? Source = null,
    string? CountryCode = null,
    string? CaptchaToken = null,
    string? Website = null) : IRequest, ICaptchaProtectedRequest
{
    /// <summary>
    /// Client IP address, populated server-side by the controller (never bound from the
    /// request body). Passed to the captcha provider for scoring.
    /// </summary>
    [JsonIgnore]
    public string? RemoteIp { get; set; }
}
