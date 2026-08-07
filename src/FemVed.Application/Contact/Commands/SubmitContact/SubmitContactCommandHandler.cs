using System.Net;
using FemVed.Application.Interfaces;
using FemVed.Domain.Exceptions;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FemVed.Application.Contact.Commands.SubmitContact;

/// <summary>
/// Handles <see cref="SubmitContactCommand"/>.
/// Anti-spam gate runs first: the honeypot must be empty and the bot-challenge token
/// must verify. Only then is a notification email sent to every address listed in the
/// <c>ADMIN_NOTIFICATION_EMAILS</c> configuration value. No email is sent to the
/// submitter-supplied address (removed to close the open-relay abuse vector).
/// </summary>
public sealed class SubmitContactCommandHandler : IRequestHandler<SubmitContactCommand>
{
    private readonly IEmailService _email;
    private readonly ICaptchaVerifier _captcha;
    private readonly IConfiguration _config;
    private readonly ILogger<SubmitContactCommandHandler> _logger;

    /// <summary>Initialises the handler with required services.</summary>
    public SubmitContactCommandHandler(
        IEmailService email,
        ICaptchaVerifier captcha,
        IConfiguration config,
        ILogger<SubmitContactCommandHandler> logger)
    {
        _email   = email;
        _captcha = captcha;
        _config  = config;
        _logger  = logger;
    }

    /// <summary>Runs the anti-spam gate, then sends the admin-notification email(s).</summary>
    public async Task Handle(SubmitContactCommand request, CancellationToken cancellationToken)
    {
        var name    = request.Name.Trim();
        var email   = request.Email.Trim();
        var message = request.Message.Trim();

        // ── Honeypot ─────────────────────────────────────────────────────────────
        // Real users never see or fill the Website field. A non-empty value means a bot.
        // Silently accept (the caller returns 202) so the bot believes it succeeded and
        // does not adapt — but send nothing.
        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            _logger.LogWarning("Contact form: honeypot tripped for {Email} — submission dropped", email);
            return;
        }

        // ── Bot-challenge verification ────────────────────────────────────────────
        var captchaValid = await _captcha.VerifyAsync(request.CaptchaToken ?? string.Empty, request.RemoteIp, cancellationToken);
        if (!captchaValid)
        {
            _logger.LogWarning("Contact form: captcha verification failed for {Email}", email);
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["captchaToken"] = new[] { "Bot verification failed. Please try again." }
            });
        }

        _logger.LogInformation("Contact form submitted by {Email}", email);

        // ── Admin notification(s) ──────────────────────────────────────────────────
        var adminEmails = (_config["ADMIN_NOTIFICATION_EMAILS"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (adminEmails.Length == 0)
        {
            _logger.LogWarning("Contact form: ADMIN_NOTIFICATION_EMAILS is empty — admin notification not sent");
            return;
        }

        var adminHtml = $@"
<p>You have a new message from the FemVed contact form:</p>
<table cellpadding=""4"" style=""border-collapse:collapse;"">
<tr><td><strong>Name</strong></td><td>{WebUtility.HtmlEncode(name)}</td></tr>
<tr><td><strong>Email</strong></td><td>{WebUtility.HtmlEncode(email)}</td></tr>
</table>
<p><strong>Message</strong></p>
<blockquote style=""border-left:3px solid #56131b;padding:8px 12px;color:#222;background:#faf6f6;"">
{WebUtility.HtmlEncode(message).Replace("\n", "<br/>")}
</blockquote>
<p style=""color:#666;font-size:12px;"">Reply directly to this email to respond — Reply-To is set to the submitter.</p>";

        foreach (var admin in adminEmails)
        {
            try
            {
                await _email.SendRawAsync(
                    toEmail:      admin,
                    toName:       "FemVed Admin",
                    subject:      $"New contact form message from {name}",
                    htmlBody:     adminHtml,
                    replyToEmail: email,
                    cancellationToken: cancellationToken);

                _logger.LogInformation("Contact form: admin notification sent to {AdminEmail}", admin);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Contact form: failed to send admin notification to {AdminEmail}", admin);
            }
        }
    }
}
