using Domain.Exceptions;
using Emails.Write.Api.Domain;
using Emails.Write.Api.Domain.Entities;
using Emails.Write.Api.Domain.Enums;
using Emails.Write.Api.Domain.ValueObjects;

namespace Emails.Write.Api.UnitTests.Domain.Entities;

public sealed class EmailMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 01, 01, 12, 00, 00, TimeSpan.Zero);

    private static EmailAddress ValidRecipient => EmailAddress.Create("user@example.com");
    private static EmailBody ValidBody => EmailBody.Create("Hello");

    [Fact]
    public void CreateScheduled_WithValidData_ShouldCreatePendingMessage()
    {
        // Arrange
        var scheduledAt = Now.AddHours(1);

        // Act
        var message = EmailMessage.CreateScheduled(
            ValidRecipient,
            ValidBody,
            scheduledAt,
            Now);

        // Assert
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
        // Act
        var ex = Assert.Throws<DomainException>(() =>
            EmailMessage.CreateScheduled(ValidRecipient, ValidBody, Now, Now));

        // Assert
        Assert.Equal("ScheduledAt must be in the future.", ex.Message);
    }

    [Fact]
    public void CreateScheduled_WhenScheduledAtIsInPast_ShouldThrowDomainException()
    {
        // Act
        var ex = Assert.Throws<DomainException>(() =>
            EmailMessage.CreateScheduled(ValidRecipient, ValidBody, Now.AddSeconds(-1), Now));

        // Assert
        Assert.Equal("ScheduledAt must be in the future.", ex.Message);
    }

    [Fact]
    public void CreateScheduled_WhenScheduledAtIsTooFarInFuture_ShouldThrowDomainException()
    {
        // Arrange
        var scheduledAt = Now.AddDays(EmailsWriteApiDomainConstValues.EMAIL_MAX_FUTURE_DAYS + 1);

        // Act
        var ex = Assert.Throws<DomainException>(() =>
            EmailMessage.CreateScheduled(ValidRecipient, ValidBody, scheduledAt, Now));

        // Assert
        Assert.Equal(
            $"ScheduledAt cannot be more than {EmailsWriteApiDomainConstValues.EMAIL_MAX_FUTURE_DAYS} days ahead.",
            ex.Message);
    }

    [Fact]
    public void CreateScheduled_WhenScheduledAtIsExactlyMaxFutureDays_ShouldNotThrow()
    {
        // Arrange
        var scheduledAt = Now.AddDays(EmailsWriteApiDomainConstValues.EMAIL_MAX_FUTURE_DAYS);

        // Act
        var message = EmailMessage.CreateScheduled(
            ValidRecipient,
            ValidBody,
            scheduledAt,
            Now);

        // Assert
        Assert.Equal(scheduledAt, message.ScheduledAt);
        Assert.Equal(scheduledAt, message.NextAttemptAt);
    }
}
