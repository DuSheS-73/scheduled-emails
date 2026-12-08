using Emails.Sender.Worker.Application.Policies;
using Emails.Sender.Worker.Application.Services;
using Emails.Sender.Worker.Configuration;
using Emails.Sender.Worker.Contracts;
using Emails.Sender.Worker.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UnitTests.Helpers;

namespace Emails.Sender.Worker.UnitTests;

public sealed class EmailDispatcherTests
{
    private static readonly DateTimeOffset Now =
        new(2024, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly WorkerOptions DefaultWorkerOptions = new()
    {
        BatchSize = 20,
        MaxBatchesPerCycle = 10,
        PollIntervalSeconds = 3600,
        LeaseDurationMinutes = 5
    };

    private static readonly RetryPolicyOptions DefaultRetryOptions = new()
    {
        MaxAttempts = 5,
        BackoffBaseSeconds = 60,
        BackoffMaxMinutes = 60
    };

    [Fact]
    public async Task ExecuteAsync_WhenNoEmails_DoesNotOpenSmtpSession()
    {
        var claims = 0;

        var repoMock = new Mock<IEmailMessageRepository>();
        repoMock
            .Setup(r => r.ClaimBatchAsync(
                It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<int, string, TimeSpan, DateTimeOffset, CancellationToken>(
                (_, _, _, _, _) => Interlocked.Increment(ref claims))
            .ReturnsAsync(Array.Empty<ClaimedEmail>());

        var senderMock = new Mock<IEmailSenderService>();

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher, () => Volatile.Read(ref claims) >= 1);

        senderMock.Verify(
            s => s.OpenSessionAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenBatchExists_SendsAndMarksEachAsSent()
    {
        var first = CreateEmail("first@example.com");
        var second = CreateEmail("second@example.com");

        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { first, second });

        var repoMock = CreateRepoMock(batches);
        var sessionMock = CreateSessionMock();
        var senderMock = CreateSenderMock(sessionMock);

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher,
            () => sessionMock.Invocations
                .Count(i => i.Method.Name == nameof(IEmailSendSession.SendAsync)) >= 2);

        repoMock.Verify(r => r.MarkSentAsync(
            first.Id, It.IsAny<string>(), Now, It.IsAny<CancellationToken>()), Times.Once);
        repoMock.Verify(r => r.MarkSentAsync(
            second.Id, It.IsAny<string>(), Now, It.IsAny<CancellationToken>()), Times.Once);

        sessionMock.Verify(s => s.SendAsync(
            "first@example.com", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        sessionMock.Verify(s => s.SendAsync(
            "second@example.com", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenBatchSmallerThanBatchSize_StopsAfterOneClaim()
    {
        var first = CreateEmail("first@example.com");
        var second = CreateEmail("second@example.com");

        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { first, second });

        var repoMock = CreateRepoMock(batches);
        var senderMock = CreateSenderMock(CreateSessionMock());

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        int markedSent = 0;
        repoMock
            .Setup(r => r.MarkSentAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => Interlocked.Increment(ref markedSent))
            .Returns(Task.CompletedTask);

        await RunUntilAsync(dispatcher, () => Volatile.Read(ref markedSent) >= 2);

        repoMock.Verify(r => r.ClaimBatchAsync(
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Exactly(1));
    }

    [Fact]
    public async Task ExecuteAsync_RespectsMaxBatchesPerCycle()
    {
        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { CreateEmail("first@example.com") });
        batches.Enqueue(new[] { CreateEmail("second@example.com") });

        var repoMock = CreateRepoMock(batches);
        var senderMock = CreateSenderMock(CreateSessionMock());

        var dispatcher = CreateDispatcher(
            repoMock,
            senderMock,
            new WorkerOptions
            {
                BatchSize = 1,
                MaxBatchesPerCycle = 2,
                PollIntervalSeconds = 3600,
                LeaseDurationMinutes = 5
            });

        await RunUntilAsync(dispatcher,
            () => repoMock.Invocations
                .Count(i => i.Method.Name == nameof(IEmailMessageRepository.MarkSentAsync)) >= 2);

        repoMock.Verify(r => r.ClaimBatchAsync(
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task ExecuteAsync_WhenOpenSessionFails_MarksEveryMessageInBatchAsFailed()
    {
        var first = CreateEmail("first@example.com");
        var second = CreateEmail("second@example.com");

        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { first, second });

        var repoMock = CreateRepoMock(batches);
        var failedCalls = CaptureFailedCalls(repoMock);

        var senderMock = new Mock<IEmailSenderService>();
        senderMock
            .Setup(s => s.OpenSessionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("smtp down"));

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher, () => failedCalls.Count >= 2);

        Assert.Equal(2, failedCalls.Count);
        Assert.Contains(failedCalls, f => f.Id == first.Id);
        Assert.Contains(failedCalls, f => f.Id == second.Id);

        Assert.All(failedCalls, f =>
        {
            Assert.Equal("smtp down", f.Error);
            Assert.False(f.IsFinal);
            Assert.NotNull(f.NextAttemptAt);
        });
    }

    [Fact]
    public async Task ExecuteAsync_WhenSendFails_MarksFailedAndContinuesWithNext()
    {
        var bad = CreateEmail("bad@example.com");
        var good = CreateEmail("good@example.com");

        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { bad, good });

        var repoMock = CreateRepoMock(batches);
        var failedCalls = CaptureFailedCalls(repoMock);

        var sessionMock = new Mock<IEmailSendSession>();

        // Сначала общий — успешная отправка.
        sessionMock
            .Setup(s => s.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Затем специфичный — падающая отправка именно для bad@example.com.
        sessionMock
            .Setup(s => s.SendAsync(
                "bad@example.com", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        sessionMock
            .Setup(s => s.DisposeAsync())
            .Returns(ValueTask.CompletedTask);

        var senderMock = CreateSenderMock(sessionMock);
        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher,
            () => failedCalls.Count >= 1
                  && repoMock.Invocations.Count(
                        i => i.Method.Name == nameof(IEmailMessageRepository.MarkSentAsync)) >= 1);

        var failed = Assert.Single(failedCalls);
        Assert.Equal(bad.Id, failed.Id);
        Assert.Equal("boom", failed.Error);
        Assert.False(failed.IsFinal);
        Assert.NotNull(failed.NextAttemptAt);

        repoMock.Verify(r => r.MarkSentAsync(
            good.Id, It.IsAny<string>(), Now, It.IsAny<CancellationToken>()),
            Times.Once);

        sessionMock.Verify(s => s.SendAsync(
            "good@example.com", It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenSendFailsOnLastAttempt_MarksAsFinalWithoutNextAttempt()
    {
        var message = CreateEmail("last@example.com", attemptsMade: 5);

        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { message });

        var repoMock = CreateRepoMock(batches);
        var failedCalls = CaptureFailedCalls(repoMock);

        var sessionMock = new Mock<IEmailSendSession>();
        sessionMock
            .Setup(s => s.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("final failure"));
        sessionMock
            .Setup(s => s.DisposeAsync())
            .Returns(ValueTask.CompletedTask);

        var senderMock = CreateSenderMock(sessionMock);

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher, () => failedCalls.Count >= 1);

        var failed = Assert.Single(failedCalls);
        Assert.Equal(message.Id, failed.Id);
        Assert.True(failed.IsFinal);
        Assert.Null(failed.NextAttemptAt);

        repoMock.Verify(r => r.MarkFailedAsync(
            message.Id,
            It.IsAny<string>(),
            "final failure",
            true,
            null,
            Now,
            It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_TruncatesLongErrorMessageTo2000Characters()
    {
        var longError = new string('x', 2500);

        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { CreateEmail() });

        var repoMock = CreateRepoMock(batches);
        var failedCalls = CaptureFailedCalls(repoMock);

        var sessionMock = new Mock<IEmailSendSession>();
        sessionMock
            .Setup(s => s.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(longError));
        sessionMock
            .Setup(s => s.DisposeAsync())
            .Returns(ValueTask.CompletedTask);

        var senderMock = CreateSenderMock(sessionMock);
        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher, () => failedCalls.Count >= 1);

        var failed = Assert.Single(failedCalls);
        Assert.Equal(2000, failed.Error.Length);
        Assert.Equal(new string('x', 2000), failed.Error);
    }

    [Fact]
    public async Task ExecuteAsync_WhenMarkSentFails_StillProcessesRemainingMessages()
    {
        var first = CreateEmail("first@example.com");
        var second = CreateEmail("second@example.com");

        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { first, second });

        var repoMock = CreateRepoMock(batches);
        repoMock
            .Setup(r => r.MarkSentAsync(
                first.Id, It.IsAny<string>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("MarkSent failed"));

        var sessionMock = CreateSessionMock();
        var senderMock = CreateSenderMock(sessionMock);

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher,
            () => sessionMock.Invocations
                .Count(i => i.Method.Name == nameof(IEmailSendSession.SendAsync)) >= 2);

        sessionMock.Verify(s => s.SendAsync(
            first.Recipient, It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
        sessionMock.Verify(s => s.SendAsync(
            second.Recipient, It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);

        repoMock.Verify(r => r.MarkSentAsync(
            second.Id, It.IsAny<string>(), Now, It.IsAny<CancellationToken>()),
            Times.Once);

        repoMock.Verify(r => r.MarkFailedAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<bool>(), It.IsAny<DateTimeOffset?>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_DisposesSmtpSessionAfterBatch()
    {
        var batches = new Queue<IReadOnlyList<ClaimedEmail>>();
        batches.Enqueue(new[] { CreateEmail() });

        var repoMock = CreateRepoMock(batches);
        var sessionMock = CreateSessionMock();
        var senderMock = CreateSenderMock(sessionMock);

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunUntilAsync(dispatcher,
            () => sessionMock.Invocations
                .Count(i => i.Method.Name == nameof(IEmailSendSession.SendAsync)) >= 1);

        sessionMock.Verify(s => s.DisposeAsync(), Times.Once);
    }

    #region Helpers

    private async Task RunUntilAsync(EmailDispatcher dispatcher, Func<bool> condition, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(5);
        using var cts = new CancellationTokenSource(limit);

        await dispatcher.StartAsync(cts.Token);

        try
        {
            var startedAt = DateTime.UtcNow;

            while (!condition())
            {
                if (DateTime.UtcNow - startedAt > limit)
                {
                    throw new TimeoutException("Condition was not met in time.");
                }

                await Task.Delay(10);
            }
        }
        finally
        {
            cts.Cancel();
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    private static Mock<IEmailMessageRepository> CreateRepoMock(
        Queue<IReadOnlyList<ClaimedEmail>> batches)
    {
        var repoMock = new Mock<IEmailMessageRepository>();

        repoMock
            .Setup(r => r.ClaimBatchAsync(
                It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => batches.Count > 0
                ? batches.Dequeue()
                : Array.Empty<ClaimedEmail>());

        repoMock
            .Setup(r => r.MarkSentAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        repoMock
            .Setup(r => r.MarkFailedAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<bool>(), It.IsAny<DateTimeOffset?>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return repoMock;
    }

    private static Mock<IEmailSendSession> CreateSessionMock()
    {
        var sessionMock = new Mock<IEmailSendSession>();
        sessionMock
            .Setup(s => s.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        sessionMock
            .Setup(s => s.DisposeAsync())
            .Returns(ValueTask.CompletedTask);
        return sessionMock;
    }

    private static Mock<IEmailSenderService> CreateSenderMock(
        Mock<IEmailSendSession> sessionMock)
    {
        var senderMock = new Mock<IEmailSenderService>();
        senderMock
            .Setup(s => s.OpenSessionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(sessionMock.Object);
        return senderMock;
    }

    private static List<MarkFailedCapture> CaptureFailedCalls(
        Mock<IEmailMessageRepository> repoMock)
    {
        var calls = new List<MarkFailedCapture>();
        var sync = new object();

        repoMock
            .Setup(r => r.MarkFailedAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<bool>(), It.IsAny<DateTimeOffset?>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, string, string, bool, DateTimeOffset?, DateTimeOffset, CancellationToken>(
                (id, _, error, isFinal, next, _, _) =>
                {
                    lock (sync)
                    {
                        calls.Add(new MarkFailedCapture(id, error, isFinal, next));
                    }
                })
            .Returns(Task.CompletedTask);

        return calls;
    }

    private static EmailDispatcher CreateDispatcher(
        Mock<IEmailMessageRepository> repoMock,
        Mock<IEmailSenderService> senderMock,
        WorkerOptions? workerOptions = null,
        RetryPolicyOptions? retryOptions = null)
    {
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(c => c.GetUtcNow()).Returns(Now);

        var retryPolicy = new RetryPolicy(
            MockHelper.MockOptions(retryOptions ?? DefaultRetryOptions),
            clockMock.Object);

        return new EmailDispatcher(
            repoMock.Object,
            senderMock.Object,
            retryPolicy,
            MockHelper.MockOptions(workerOptions ?? DefaultWorkerOptions),
            clockMock.Object,
            NullLogger<EmailDispatcher>.Instance);
    }

    private static ClaimedEmail CreateEmail(
        string recipient = "user@example.com",
        int attemptsMade = 1) =>
        new(Guid.NewGuid(), recipient, "body", attemptsMade, Now);

    private sealed record MarkFailedCapture(
        Guid Id,
        string Error,
        bool IsFinal,
        DateTimeOffset? NextAttemptAt);

    #endregion
}
