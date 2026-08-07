using System.Net.Http.Json;
using System.Text.Json.Serialization;
using FemVed.Application.Interfaces;
using FemVed.Infrastructure.Security.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FemVed.Infrastructure.Security;

/// <summary>
/// Verifies Cloudflare Turnstile tokens against the siteverify endpoint
/// (https://developers.cloudflare.com/turnstile/get-started/server-side-validation/).
/// Implements <see cref="ICaptchaVerifier"/> so the contact form (and any future caller)
/// stays decoupled from the specific bot-challenge provider.
/// </summary>
public sealed class TurnstileCaptchaVerifier : ICaptchaVerifier
{
    private const string SiteVerifyEndpoint = "https://challenges.cloudflare.com/turnstile/v0/siteverify";

    private readonly HttpClient _http;
    private readonly TurnstileOptions _options;
    private readonly ILogger<TurnstileCaptchaVerifier> _logger;

    /// <summary>Initialises the verifier with an HTTP client, typed options, and a logger.</summary>
    public TurnstileCaptchaVerifier(
        HttpClient http,
        IOptions<TurnstileOptions> options,
        ILogger<TurnstileCaptchaVerifier> logger)
    {
        _http    = http;
        _options = options.Value;
        _logger  = logger;
    }

    /// <inheritdoc/>
    public async Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken cancellationToken = default)
    {
        // No secret configured — treat verification as disabled (local dev only).
        if (string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            _logger.LogWarning("Turnstile: TURNSTILE_SECRET_KEY is not set — skipping verification (token treated as valid).");
            return true;
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var form = new Dictionary<string, string>
        {
            ["secret"]   = _options.SecretKey,
            ["response"] = token,
        };

        if (!string.IsNullOrWhiteSpace(remoteIp))
        {
            form["remoteip"] = remoteIp;
        }

        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await _http.PostAsync(SiteVerifyEndpoint, content, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Turnstile: siteverify returned {StatusCode} — treating token as invalid.", response.StatusCode);
                return false;
            }

            var result = await response.Content.ReadFromJsonAsync<TurnstileResponse>(cancellationToken);

            if (result is null)
            {
                _logger.LogWarning("Turnstile: siteverify returned an unparseable body — treating token as invalid.");
                return false;
            }

            if (!result.Success)
            {
                _logger.LogInformation(
                    "Turnstile: verification failed. Error codes: {ErrorCodes}",
                    result.ErrorCodes is null ? "(none)" : string.Join(", ", result.ErrorCodes));
            }

            return result.Success;
        }
        catch (Exception ex)
        {
            // Fail closed: a verification outage must not become an open door for spam.
            _logger.LogError(ex, "Turnstile: siteverify call threw — treating token as invalid.");
            return false;
        }
    }

    private sealed record TurnstileResponse(
        [property: JsonPropertyName("success")]      bool Success,
        [property: JsonPropertyName("error-codes")]  string[]? ErrorCodes);
}
