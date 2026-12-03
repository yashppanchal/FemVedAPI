using System.Linq.Expressions;
using FemVed.Application.Interfaces;
using FemVed.Application.Waitlist.Commands.JoinWaitlist;
using FemVed.Domain.Entities;
using FemVed.Domain.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FemVed.Tests.Unit.Waitlist;

public class JoinWaitlistCommandHandlerTests
{
    private readonly List<WaitlistEntry> _stored = new();
    private readonly Mock<IRepository<WaitlistEntry>> _waitlist = new();
    private readonly Mock<IUnitOfWork> _uow = new();

    public JoinWaitlistCommandHandlerTests()
    {
        // Evaluate the handler's real predicate against an in-memory list.
        _waitlist
            .Setup(r => r.AnyAsync(It.IsAny<Expression<Func<WaitlistEntry, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<WaitlistEntry, bool>> p, CancellationToken _) => _stored.Any(p.Compile()));
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
    }

    private JoinWaitlistCommandHandler CreateHandler() =>
        new(_waitlist.Object, _uow.Object, NullLogger<JoinWaitlistCommandHandler>.Instance);

    private static JoinWaitlistCommand Command(string email, string? website = null) =>
        new(email, Source: "home-hero", CountryCode: "gb", CaptchaToken: "token", Website: website);

    [Fact]
    public async Task Handle_NewEmail_StoresNormalisedEntry()
    {
        WaitlistEntry? added = null;
        _waitlist.Setup(r => r.AddAsync(It.IsAny<WaitlistEntry>()))
                 .Callback<WaitlistEntry>(e => added = e)
                 .Returns(Task.CompletedTask);

        await CreateHandler().Handle(Command("  Jane.Doe@Example.COM "), CancellationToken.None);

        Assert.NotNull(added);
        Assert.Equal("jane.doe@example.com", added!.Email);
        Assert.Equal("home-hero", added.Source);
        Assert.Equal("GB", added.CountryCode);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_EmailAlreadyOnList_ThrowsValidationExceptionOnEmail()
    {
        _stored.Add(new WaitlistEntry { Email = "jane.doe@example.com" });

        var ex = await Assert.ThrowsAsync<ValidationException>(
            () => CreateHandler().Handle(Command("JANE.DOE@example.com"), CancellationToken.None));

        Assert.True(ex.Errors.ContainsKey("email"));
        Assert.Equal(JoinWaitlistCommandHandler.AlreadyOnWaitlistMessage, ex.Errors["email"][0]);
        _waitlist.Verify(r => r.AddAsync(It.IsAny<WaitlistEntry>()), Times.Never);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_HoneypotFilled_DropsSilently()
    {
        await CreateHandler().Handle(Command("bot@example.com", website: "http://spam"), CancellationToken.None);

        _waitlist.Verify(r => r.AddAsync(It.IsAny<WaitlistEntry>()), Times.Never);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ConcurrentDuplicateInsert_ThrowsValidationException()
    {
        // Passes the pre-check, then the unique index rejects the insert because a parallel
        // request stored the same email first.
        _waitlist.Setup(r => r.AddAsync(It.IsAny<WaitlistEntry>())).Returns(Task.CompletedTask);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _stored.Add(new WaitlistEntry { Email = "race@example.com" }))
            .ThrowsAsync(new InvalidOperationException("unique violation"));

        var ex = await Assert.ThrowsAsync<ValidationException>(
            () => CreateHandler().Handle(Command("race@example.com"), CancellationToken.None));

        Assert.True(ex.Errors.ContainsKey("email"));
    }

    [Fact]
    public async Task Handle_SaveFailsForOtherReason_Rethrows()
    {
        _waitlist.Setup(r => r.AddAsync(It.IsAny<WaitlistEntry>())).Returns(Task.CompletedTask);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateHandler().Handle(Command("ok@example.com"), CancellationToken.None));
    }
}
