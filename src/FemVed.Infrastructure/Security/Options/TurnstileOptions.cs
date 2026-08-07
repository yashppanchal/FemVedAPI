namespace FemVed.Infrastructure.Security.Options;

/// <summary>
/// Typed configuration for Cloudflare Turnstile bot verification.
/// Bound from environment variables via the Options pattern in
/// <c>InfrastructureServiceExtensions</c>.
/// </summary>
public sealed class TurnstileOptions
{
    /// <summary>
    /// Turnstile secret key used for server-side verification (never sent to the browser).
    /// When empty, verification is treated as disabled and all tokens pass — intended only
    /// for local development where no key is configured.
    /// </summary>
    public string SecretKey { get; set; } = string.Empty;
}
