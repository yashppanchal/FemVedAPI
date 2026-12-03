using MediatR;

namespace FemVed.Application.Waitlist.Commands.JoinWaitlist;

/// <summary>
/// Adds an email address to the home-page waitlist. Idempotent: submitting an email that is
/// already on the list succeeds without creating a duplicate (and without revealing that the
/// email was already present).
/// </summary>
/// <param name="Email">Email address to add.</param>
/// <param name="Source">Optional tag for where on the site the signup happened (e.g. <c>home-hero</c>).</param>
/// <param name="CountryCode">Optional client-detected country code (IN / GB / US).</param>
/// <param name="Website">
/// Honeypot field. Hidden from real users via CSS, so it is always empty on genuine
/// submissions. Any non-empty value indicates a bot and the submission is silently dropped.
/// </param>
public sealed record JoinWaitlistCommand(
    string Email,
    string? Source = null,
    string? CountryCode = null,
    string? Website = null) : IRequest;
