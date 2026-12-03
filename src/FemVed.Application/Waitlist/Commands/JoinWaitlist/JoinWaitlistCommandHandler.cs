using FemVed.Application.Interfaces;
using FemVed.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FemVed.Application.Waitlist.Commands.JoinWaitlist;

/// <summary>
/// Handles <see cref="JoinWaitlistCommand"/>. Applies the honeypot check, normalises the email
/// and inserts a <see cref="WaitlistEntry"/> unless the email is already on the list.
/// </summary>
public sealed class JoinWaitlistCommandHandler : IRequestHandler<JoinWaitlistCommand>
{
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

    /// <summary>Adds the email to the waitlist (no-op if already present or honeypot tripped).</summary>
    public async Task Handle(JoinWaitlistCommand request, CancellationToken cancellationToken)
    {
        _logger.LogInformation("JoinWaitlist: start");

        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            _logger.LogWarning("JoinWaitlist: honeypot tripped — submission dropped");
            return;
        }

        var email = request.Email.Trim().ToLowerInvariant();

        if (await _waitlist.AnyAsync(w => w.Email == email, cancellationToken))
        {
            _logger.LogInformation("JoinWaitlist: email already on waitlist — no-op");
            return;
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
            // the unique index then rejects the second insert. Treat that as success.
            if (await _waitlist.AnyAsync(w => w.Email == email, cancellationToken))
            {
                _logger.LogInformation("JoinWaitlist: concurrent duplicate insert ignored");
                return;
            }

            _logger.LogError(ex, "JoinWaitlist: failed to save waitlist entry");
            throw;
        }

        _logger.LogInformation("JoinWaitlist: email added to waitlist");
    }
}
