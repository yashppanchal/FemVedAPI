namespace FemVed.Domain.Entities;

/// <summary>
/// An email address captured by the public "Join the waitlist" form on the home page.
/// Submitted via <c>POST /api/v1/waitlist</c>. One row per unique (lower-cased) email.
/// </summary>
public class WaitlistEntry
{
    /// <summary>Primary key (UUID).</summary>
    public Guid Id { get; set; }

    /// <summary>Email address, trimmed and lower-cased. Unique.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// Optional free-text tag identifying where the signup came from
    /// (e.g. <c>home-hero</c>, <c>home-footer</c>). Useful for campaign attribution.
    /// </summary>
    public string? Source { get; set; }

    /// <summary>Optional country code reported by the client (IN / GB / US).</summary>
    public string? CountryCode { get; set; }

    /// <summary>UTC timestamp when the email joined the waitlist.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
