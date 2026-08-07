namespace FemVed.Application.Interfaces;

/// <summary>
/// Verifies a client-supplied bot-challenge token (e.g. Cloudflare Turnstile,
/// Google reCAPTCHA) against the provider's server-side verification endpoint.
/// The concrete implementation lives in the Infrastructure layer so the provider
/// can be swapped without touching Application code.
/// </summary>
public interface ICaptchaVerifier
{
    /// <summary>
    /// Validates the supplied challenge token.
    /// </summary>
    /// <param name="token">The challenge token produced by the client-side widget.</param>
    /// <param name="remoteIp">The client's IP address, if known — passed to the provider for extra scoring. Optional.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if the token is valid and the request is deemed human; otherwise <c>false</c>.</returns>
    Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken cancellationToken = default);
}
