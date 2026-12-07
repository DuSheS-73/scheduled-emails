using Domain.Exceptions;
using Domain.Helpers;
using Emails.Write.Api.Domain.Entities;
using Emails.Write.Api.Domain.Enums;
using Emails.Write.Api.Domain.ValueObjects;

namespace Emails.Write.Api.UnitTests.Domain.Entities;

public sealed class EmailMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 01, 01, 12, 00, 00, TimeSpan.Zero);

    private static EmailAddress ValidRecipient => new("user@example.com");
    private static EmailBody ValidBody => new("Hello");

    [Fact]
    public void CreateScheduled_WithValidData_ShouldCreatePendingMessage()
    {
        var scheduledAt = Now.AddHours(1);

        var message = EmailMessage.CreateScheduled(
            ValidRecipient,
            ValidBody,
            scheduledAt,
            Now);

        Assert.NotEqual(Guid.Empty, message.Id);
        Assert.Equal(ValidRecipient, message.Recipient);
        Assert.Equal(ValidBody, message.Body);
        Assert.Equal(scheduledAt, message.ScheduledAt);
        Assert.Equal(scheduledAt, message.NextAttemptAt);
        Assert.Equal(EmailMessageStatus.Pending, message.Status);
        Assert.Equal(0, message.Attempts);
        Assert.Equal(Now, message.CreatedAt);
        Assert.Equal(Now, message.UpdatedAt);
        Assert.Null(message.LastError);
        Assert.Null(message.LockedBy);
        Assert.Null(message.LockedUntil);
    }

    [Fact]
    public void CreateScheduled_WhenScheduledAtEqualsNow_ShouldThrowDomainException()
    {
        var ex = Assert.Throws<DomainException>(() =>
            EmailMessage.CreateScheduled(ValidRecipient, ValidBody, Now, Now));

        Assert.Equal("ScheduledAt must be in the future.", ex.Message);
    }

    [Fact]
    public void CreateScheduled_WhenScheduledAtIsInPast_ShouldThrowDomainException()
    {
        var ex = Assert.Throws<DomainException>(() =>
            EmailMessage.CreateScheduled(ValidRecipient, ValidBody, Now.AddSeconds(-1), Now));

        Assert.Equal("ScheduledAt must be in the future.", ex.Message);
    }

    [Fact]
    public void CreateScheduled_WhenScheduledAtIsTooFarInFuture_ShouldThrowDomainException()
    {
        var scheduledAt = Now.AddDays(DomainConstValues.EMAIL_MAX_FUTURE_DAYS + 1);

        var ex = Assert.Throws<DomainException>(() =>
            EmailMessage.CreateScheduled(ValidRecipient, ValidBody, scheduledAt, Now));

        Assert.Equal(
            $"ScheduledAt cannot be more than {DomainConstValues.EMAIL_MAX_FUTURE_DAYS} days ahead.",
            ex.Message);
    }

    [Fact]
    public void CreateScheduled_WhenScheduledAtIsExactlyMaxFutureDays_ShouldNotThrow()
    {
        var scheduledAt = Now.AddDays(DomainConstValues.EMAIL_MAX_FUTURE_DAYS);

        var message = EmailMessage.CreateScheduled(
            ValidRecipient,
            ValidBody,
            scheduledAt,
            Now);

        Assert.Equal(scheduledAt, message.ScheduledAt);
        Assert.Equal(scheduledAt, message.NextAttemptAt);
    }
}
