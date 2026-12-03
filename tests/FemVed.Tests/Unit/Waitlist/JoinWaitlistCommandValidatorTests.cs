using FemVed.Application.Waitlist.Commands.JoinWaitlist;

namespace FemVed.Tests.Unit.Waitlist;

public class JoinWaitlistCommandValidatorTests
{
    private readonly JoinWaitlistCommandValidator _validator = new();

    [Fact]
    public void Validate_ValidCommand_Passes()
    {
        var result = _validator.Validate(new JoinWaitlistCommand("jane@example.com", CaptchaToken: "token"));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_MissingCaptchaToken_Fails()
    {
        var result = _validator.Validate(new JoinWaitlistCommand("jane@example.com"));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(JoinWaitlistCommand.CaptchaToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void Validate_BadEmail_Fails(string email)
    {
        var result = _validator.Validate(new JoinWaitlistCommand(email, CaptchaToken: "token"));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(JoinWaitlistCommand.Email));
    }

    [Fact]
    public void Validate_HoneypotFilled_StillPassesValidation()
    {
        // The honeypot is handled silently by the handler, never as a validation error.
        var result = _validator.Validate(
            new JoinWaitlistCommand("jane@example.com", CaptchaToken: "token", Website: "spam"));

        Assert.True(result.IsValid);
    }
}
