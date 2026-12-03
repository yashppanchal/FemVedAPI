using FemVed.Application.Interfaces;
using FemVed.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using ValidationException = FemVed.Domain.Exceptions.ValidationException;

namespace FemVed.Application.Waitlist.Commands.JoinWaitlist;

/// <summary>
/// Handles <see cref="JoinWaitlistCommand"/>. The bot-challenge token is verified upstream by
/// <c>CaptchaVerificationBehaviour</c> (the command implements <see cref="ICaptchaProtectedRequest"/>),
/// so duplicate checks only ever run for verified humans. This handler applies the honeypot
/// check, normalises the email, rejects emails already on the list and inserts a
/// <see cref="WaitlistEntry"/>.
/// </summary>
public sealed class JoinWaitlistCommandHandler : IRequestHandler<JoinWaitlistCommand>
{
    /// <summary>Message returned when the email is already on the waitlist.</summary>
    public const string AlreadyOnWaitlistMessage = "This email is already on the waitlist.";

    private readonly IRepository<WaitlistEntry> _waitlist;
    private readonly IUnitOfWork _uow;
    private readonly ILogger<JoinWaitlistCommandHandler> _logger;

    /// <summary>Initialises the handler with required services.</summary>
    public JoinWaitlistCommandHandler(
        IRepository<WaitlistEntry> waitlist,
        IUnitOfWork uow,
        ILogger<JoinWaitlistCommandHandler> logger)
    {
        _waitlist = waitlist;
        _uow      = uow;
        _logger   = logger;
    }

    /// <summary>Adds the email to the waitlist.</summary>
    /// <exception cref="ValidationException">Thrown when the email is already on the waitlist.</exception>
    public async Task Handle(JoinWaitlistCommand request, CancellationToken cancellationToken)
    {
        _logger.LogInformation("JoinWaitlist: start");

        // ── Honeypot ─────────────────────────────────────────────────────────────
        // Real users never see or fill the Website field. Silently accept (202) so the bot
        // believes it succeeded and does not adapt — but store nothing.
        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            _logger.LogWarning("JoinWaitlist: honeypot tripped — submission dropped");
            return;
        }

        var email = request.Email.Trim().ToLowerInvariant();

        if (await _waitlist.AnyAsync(w => w.Email == email, cancellationToken))
        {
            _logger.LogInformation("JoinWaitlist: email already on waitlist — rejected");
            throw AlreadyOnWaitlist();
        }

        await _waitlist.AddAsync(new WaitlistEntry
        {
            Id          = Guid.NewGuid(),
            Email       = email,
            Source      = string.IsNullOrWhiteSpace(request.Source) ? null : request.Source.Trim(),
            CountryCode = string.IsNullOrWhiteSpace(request.CountryCode) ? null : request.CountryCode.Trim().ToUpperInvariant(),
            CreatedAt   = DateTimeOffset.UtcNow,
        });

        try
        {
            await _uow.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Two concurrent submissions of the same email can both pass the AnyAsync check;
            // the unique index (uq_waitlist_entries_email) then rejects the second insert.
            if (await _waitlist.AnyAsync(w => w.Email == email, cancellationToken))
            {
                _logger.LogInformation("JoinWaitlist: concurrent duplicate insert rejected");
                throw AlreadyOnWaitlist();
            }

            _logger.LogError(ex, "JoinWaitlist: failed to save waitlist entry");
            throw;
        }

        _logger.LogInformation("JoinWaitlist: email added to waitlist");
    }

    private static ValidationException AlreadyOnWaitlist() =>
        new(new Dictionary<string, string[]>
        {
            ["email"] = new[] { AlreadyOnWaitlistMessage }
        });
}
