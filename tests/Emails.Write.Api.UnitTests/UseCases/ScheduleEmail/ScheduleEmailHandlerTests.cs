using Domain.Exceptions;
using Emails.Write.Api.Domain;
using Emails.Write.Api.Domain.Entities;
using Emails.Write.Api.Domain.Enums;
using Emails.Write.Api.Domain.Repositories;
using Emails.Write.Api.UseCases.ScheduleEmail;
using Moq;

namespace Emails.Write.Api.UnitTests.UseCases.ScheduleEmail;

public sealed class ScheduleEmailHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 01, 01, 12, 00, 00, TimeSpan.Zero);

    /// <summary>
    /// Strict-мок TimeProvider: GetUtcNow() всегда возвращает Now,
    /// любой другой вызов — MockException.
    /// </summary>
    private static Mock<TimeProvider> CreateClock()
    {
        var mock = new Mock<TimeProvider>(MockBehavior.Strict);
        mock.Setup(c => c.GetUtcNow()).Returns(Now);
        return mock;
    }

    [Fact]
    public async Task HandleAsync_WithValidCommand_ShouldCreateAndSaveEmailMessage()
    {
        // Arrange
        var scheduledAt = Now.AddHours(1);
        EmailMessage? captured = null;

        var repositoryMock = new Mock<IEmailMessageRepository>(MockBehavior.Strict);
        repositoryMock
            .Setup(r => r.AddAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => captured = m)
            .Returns(Task.CompletedTask);
        repositoryMock
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var clockMock = CreateClock();
        var handler = new ScheduleEmailHandler(repositoryMock.Object, clockMock.Object);

        var command = new ScheduleEmailCommand(
            " User@Example.COM ",
            " Hello ",
            scheduledAt);

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert — состояние созданной сущности
        Assert.NotNull(captured);
        var message = captured!;

        Assert.Equal("user@example.com", message.Recipient.Value);
        Assert.Equal("Hello", message.Body.Value);
        Assert.Equal(scheduledAt, message.ScheduledAt);
        Assert.Equal(scheduledAt, message.NextAttemptAt);
        Assert.Equal(EmailMessageStatus.Pending, message.Status);
        Assert.Equal(Now, message.CreatedAt);
        Assert.Equal(Now, message.UpdatedAt);

        Assert.Equal(message.Id, result.Id);
        Assert.Equal(scheduledAt, result.ScheduledAt);

        // Assert — взаимодействие с зависимостями
        repositoryMock.Verify(
            r => r.AddAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Once);
        repositoryMock.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        repositoryMock.VerifyNoOtherCalls();

        clockMock.Verify(c => c.GetUtcNow(), Times.Once);
        clockMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HandleAsync_WithInvalidRecipient_ShouldThrowAndNotSave()
    {
        // Arrange
        var repositoryMock = new Mock<IEmailMessageRepository>(MockBehavior.Strict);
        var clockMock = new Mock<TimeProvider>(MockBehavior.Strict);
        var handler = new ScheduleEmailHandler(repositoryMock.Object, clockMock.Object);

        var command = new ScheduleEmailCommand(
            "not-an-email",
            "Hello",
            Now.AddHours(1));

        // Act + Assert
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.HandleAsync(command, CancellationToken.None));

        repositoryMock.Verify(
            r => r.AddAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.VerifyNoOtherCalls();

        // Валидация получателя падает до обращения к часам.
        clockMock.Verify(c => c.GetUtcNow(), Times.Never);
        clockMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HandleAsync_WithInvalidBody_ShouldThrowAndNotSave()
    {
        // Arrange
        var repositoryMock = new Mock<IEmailMessageRepository>(MockBehavior.Strict);
        var clockMock = new Mock<TimeProvider>(MockBehavior.Strict);
        var handler = new ScheduleEmailHandler(repositoryMock.Object, clockMock.Object);

        var command = new ScheduleEmailCommand(
            "user@example.com",
            "   ",
            Now.AddHours(1));

        // Act + Assert
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.HandleAsync(command, CancellationToken.None));

        repositoryMock.Verify(
            r => r.AddAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.VerifyNoOtherCalls();

        // Валидация тела тоже падает до обращения к часам.
        clockMock.Verify(c => c.GetUtcNow(), Times.Never);
        clockMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HandleAsync_WhenScheduledAtIsInPast_ShouldThrowAndNotSave()
    {
        // Arrange
        // Валидация recipient/body прошла, дошли до EmailMessage.CreateScheduled,
        // который обращается к clock.GetUtcNow() — поэтому час нужно настроить.
        var repositoryMock = new Mock<IEmailMessageRepository>(MockBehavior.Strict);
        var clockMock = CreateClock();
        var handler = new ScheduleEmailHandler(repositoryMock.Object, clockMock.Object);

        var command = new ScheduleEmailCommand(
            "user@example.com",
            "Hello",
            Now.AddSeconds(-1));

        // Act + Assert
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.HandleAsync(command, CancellationToken.None));

        repositoryMock.Verify(
            r => r.AddAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.VerifyNoOtherCalls();

        clockMock.Verify(c => c.GetUtcNow(), Times.Once);
        clockMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HandleAsync_WhenScheduledAtIsTooFarInFuture_ShouldThrowAndNotSave()
    {
        // Arrange
        var repositoryMock = new Mock<IEmailMessageRepository>(MockBehavior.Strict);
        var clockMock = CreateClock();
        var handler = new ScheduleEmailHandler(repositoryMock.Object, clockMock.Object);

        var command = new ScheduleEmailCommand(
            "user@example.com",
            "Hello",
            Now.AddDays(EmailsWriteApiDomainConstValues.EMAIL_MAX_FUTURE_DAYS + 1));

        // Act + Assert
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.HandleAsync(command, CancellationToken.None));

        repositoryMock.Verify(
            r => r.AddAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        repositoryMock.VerifyNoOtherCalls();

        clockMock.Verify(c => c.GetUtcNow(), Times.Once);
        clockMock.VerifyNoOtherCalls();
    }
}
