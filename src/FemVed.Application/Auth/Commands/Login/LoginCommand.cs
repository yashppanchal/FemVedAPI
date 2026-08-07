using FemVed.Application.Auth.DTOs;
using FemVed.Application.Interfaces;
using MediatR;

namespace FemVed.Application.Auth.Commands.Login;

/// <summary>
/// Authenticates a user with email and password.
/// Returns a new access/refresh token pair on success.
/// </summary>
/// <param name="Email">Registered email address.</param>
/// <param name="Password">Plain-text password to verify against the stored BCrypt hash.</param>
/// <param name="CaptchaToken">Cloudflare Turnstile token — verified before credentials are checked.</param>
public record LoginCommand(
    string Email,
    string Password,
    string? CaptchaToken = null) : IRequest<AuthResponse>, ICaptchaProtectedRequest
{
    /// <summary>Client IP, set server-side by the controller (never bound from the request body).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RemoteIp { get; set; }
}
