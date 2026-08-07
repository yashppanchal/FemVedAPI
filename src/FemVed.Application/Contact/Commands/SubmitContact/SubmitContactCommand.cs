using System.Text.Json.Serialization;
using FemVed.Application.Interfaces;
using MediatR;

namespace FemVed.Application.Contact.Commands.SubmitContact;

/// <summary>
/// Submits a public contact-form message. The handler notifies all configured admins.
/// Every submission must carry a valid bot-challenge token (<see cref="CaptchaToken"/>);
/// the hidden <see cref="Website"/> honeypot must remain empty.
/// </summary>
/// <param name="Name">Submitter's full name.</param>
/// <param name="Email">Submitter's email address — used as Reply-To on the admin notification.</param>
/// <param name="Message">Free-text message from the submitter.</param>
/// <param name="CaptchaToken">Cloudflare Turnstile token produced by the client-side widget.</param>
/// <param name="Website">
/// Honeypot field. Hidden from real users via CSS, so it is always empty on genuine
/// submissions. Any non-empty value indicates an automated bot and the submission is dropped.
/// </param>
public sealed record SubmitContactCommand(
    string Name,
    string Email,
    string Message,
    string? CaptchaToken = null,
    string? Website = null) : IRequest, ICaptchaProtectedRequest
{
    /// <summary>
    /// Client IP address, populated server-side by the controller from the connection
    /// (never bound from the request body). Passed to the captcha provider for scoring.
    /// </summary>
    [JsonIgnore]
    public string? RemoteIp { get; set; }
}
