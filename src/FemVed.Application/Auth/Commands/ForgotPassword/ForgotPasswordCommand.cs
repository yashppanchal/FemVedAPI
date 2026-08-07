using FemVed.Application.Interfaces;
using MediatR;

namespace FemVed.Application.Auth.Commands.ForgotPassword;

/// <summary>
/// Initiates the password reset flow by emailing a time-limited reset link.
/// Always returns success regardless of whether the email exists (prevents enumeration).
/// </summary>
/// <param name="Email">The email address associated with the account.</param>
/// <param name="CaptchaToken">Cloudflare Turnstile token — verified before any reset email is sent.</param>
public record ForgotPasswordCommand(
    string Email,
    string? CaptchaToken = null) : IRequest, ICaptchaProtectedRequest
{
    /// <summary>Client IP, set server-side by the controller (never bound from the request body).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RemoteIp { get; set; }
}
