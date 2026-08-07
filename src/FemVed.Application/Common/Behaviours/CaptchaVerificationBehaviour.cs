using FemVed.Application.Interfaces;
using MediatR;
using Microsoft.Extensions.Logging;
using ValidationException = FemVed.Domain.Exceptions.ValidationException;

namespace FemVed.Application.Common.Behaviours;

/// <summary>
/// MediatR pipeline behaviour that enforces bot-challenge (CAPTCHA) verification for any
/// request implementing <see cref="ICaptchaProtectedRequest"/>. Requests that do not
/// implement the interface pass straight through untouched.
///
/// Runs after <see cref="ValidationBehaviour{TRequest,TResponse}"/> so structural
/// validation (including the "token is required" rule) fires first. A failed challenge
/// throws <see cref="Domain.Exceptions.ValidationException"/>, which the global exception
/// middleware maps to HTTP 400.
/// </summary>
/// <typeparam name="TRequest">MediatR request type.</typeparam>
/// <typeparam name="TResponse">MediatR response type.</typeparam>
public class CaptchaVerificationBehaviour<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly ICaptchaVerifier _captcha;
    private readonly ILogger<CaptchaVerificationBehaviour<TRequest, TResponse>> _logger;

    /// <summary>Initialises the behaviour with the captcha verifier and a logger.</summary>
    public CaptchaVerificationBehaviour(
        ICaptchaVerifier captcha,
        ILogger<CaptchaVerificationBehaviour<TRequest, TResponse>> logger)
    {
        _captcha = captcha;
        _logger  = logger;
    }

    /// <inheritdoc />
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is not ICaptchaProtectedRequest protectedRequest)
            return await next();

        var valid = await _captcha.VerifyAsync(
            protectedRequest.CaptchaToken ?? string.Empty,
            protectedRequest.RemoteIp,
            cancellationToken);

        if (!valid)
        {
            _logger.LogWarning("Captcha verification failed for {RequestType}", typeof(TRequest).Name);
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["captchaToken"] = new[] { "Bot verification failed. Please try again." }
            });
        }

        return await next();
    }
}
