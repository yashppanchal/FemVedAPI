namespace FemVed.Application.Interfaces;

/// <summary>
/// Marks a MediatR request as requiring a passing bot-challenge (CAPTCHA) verification.
/// The <c>CaptchaVerificationBehaviour</c> intercepts any request implementing this
/// interface and verifies <see cref="CaptchaToken"/> via <see cref="ICaptchaVerifier"/>
/// before the handler runs — so protecting a new command is a one-line opt-in.
/// </summary>
public interface ICaptchaProtectedRequest
{
    /// <summary>The bot-challenge token supplied by the client widget (e.g. Cloudflare Turnstile).</summary>
    string? CaptchaToken { get; }

    /// <summary>
    /// Client IP, populated server-side by the controller (never bound from the request body).
    /// Passed to the captcha provider for additional scoring. Optional.
    /// </summary>
    string? RemoteIp { get; set; }
}
