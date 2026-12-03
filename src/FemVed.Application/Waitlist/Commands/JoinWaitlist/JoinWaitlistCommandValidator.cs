using FluentValidation;

namespace FemVed.Application.Waitlist.Commands.JoinWaitlist;

/// <summary>Validates <see cref="JoinWaitlistCommand"/>.</summary>
public sealed class JoinWaitlistCommandValidator : AbstractValidator<JoinWaitlistCommand>
{
    /// <summary>Initialises validation rules.</summary>
    public JoinWaitlistCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("A valid email address is required.")
            .MaximumLength(254).WithMessage("Email must not exceed 254 characters.");

        RuleFor(x => x.Source)
            .MaximumLength(50).WithMessage("Source must not exceed 50 characters.");

        RuleFor(x => x.CountryCode)
            .MaximumLength(5).WithMessage("Country code must not exceed 5 characters.");

        RuleFor(x => x.CaptchaToken)
            .NotEmpty().WithMessage("Bot verification is required.");

        // NOTE: the Website honeypot is intentionally NOT validated here — the handler
        // silently drops tripped submissions so bots believe they succeeded.
    }
}
