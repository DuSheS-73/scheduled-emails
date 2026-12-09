using Emails.Sender.Worker.Application.Policies;
using Emails.Sender.Worker.Application.Services;
using Emails.Sender.Worker.Configuration;
using Emails.Sender.Worker.Contracts;
using Emails.Sender.Worker.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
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
        var claimCount = new AsyncCounter(1);

        var repoMock = new Mock<IEmailMessageRepository>();
        repoMock
            .Setup(r => r.ClaimBatchAsync(
                It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => claimCount.Increment())
            .ReturnsAsync(Array.Empty<ClaimedEmail>());

        var senderMock = new Mock<IEmailSenderService>();

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunAsync(dispatcher, claimCount.WaitAsync());

        senderMock.Verify(
            s => s.OpenSessionAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenBatchExists_SendsAndMarksEachAsSent()
    {
        var first = CreateEmail("first@example.com");
        var second = CreateEmail("second@example.com");

        var markedSent = new AsyncCounter(2);

        var repoMock = CreateRepoMock(
            QueueOf(new[] { first, second }),
            markSentCounter: markedSent);

        var sessionMock = CreateSessionMock();
        var senderMock = CreateSenderMock(sessionMock);

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunAsync(dispatcher, markedSent.WaitAsync());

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

        var markedSent = new AsyncCounter(2);

        var repoMock = CreateRepoMock(
            QueueOf(new[] { first, second }),
            markSentCounter: markedSent);
        var senderMock = CreateSenderMock(CreateSessionMock());

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunAsync(dispatcher, markedSent.WaitAsync());

        repoMock.Verify(r => r.ClaimBatchAsync(
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Exactly(1));
    }

    [Fact]
    public async Task ExecuteAsync_RespectsMaxBatchesPerCycle()
    {
        var markedSent = new AsyncCounter(2);

        var repoMock = CreateRepoMock(
            QueueOf(new[] { CreateEmail("first@example.com") },
                    new[] { CreateEmail("second@example.com") }),
            markSentCounter: markedSent);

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

        await RunAsync(dispatcher, markedSent.WaitAsync());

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

        var markFailed = new AsyncCounter(2);
        var failedCalls = new List<MarkFailedCapture>();

        var repoMock = CreateRepoMock(
            QueueOf(new[] { first, second }),
            markFailedCounter: markFailed,
            failedCalls: failedCalls);

        var senderMock = new Mock<IEmailSenderService>();
        senderMock
            .Setup(s => s.OpenSessionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("smtp down"));

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunAsync(dispatcher, markFailed.WaitAsync());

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

        var markedSent = new AsyncCounter(1);
        var markedFailed = new AsyncCounter(1);
        var failedCalls = new List<MarkFailedCapture>();

        var repoMock = CreateRepoMock(
            QueueOf(new[] { bad, good }),
            markSentCounter: markedSent,
            markFailedCounter: markedFailed,
            failedCalls: failedCalls);

        var sessionMock = new Mock<IEmailSendSession>();

        // Общий успех — по умолчанию.
        sessionMock
            .Setup(s => s.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Специфичный — падающая отправка именно для bad@example.com.
        sessionMock
            .Setup(s => s.SendAsync(
                "bad@example.com", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        sessionMock
            .Setup(s => s.DisposeAsync())
            .Returns(ValueTask.CompletedTask);

        var senderMock = CreateSenderMock(sessionMock);
        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunAsync(dispatcher, Task.WhenAll(
            markedFailed.WaitAsync(),
            markedSent.WaitAsync()));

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

        var markedFailed = new AsyncCounter(1);
        var failedCalls = new List<MarkFailedCapture>();

        var repoMock = CreateRepoMock(
            QueueOf(new[] { message }),
            markFailedCounter: markedFailed,
            failedCalls: failedCalls);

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

        await RunAsync(dispatcher, markedFailed.WaitAsync());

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
        var markedFailed = new AsyncCounter(1);
        var failedCalls = new List<MarkFailedCapture>();

        var repoMock = CreateRepoMock(
            QueueOf(new[] { CreateEmail() }),
            markFailedCounter: markedFailed,
            failedCalls: failedCalls);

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

        await RunAsync(dispatcher, markedFailed.WaitAsync());

        var failed = Assert.Single(failedCalls);
        Assert.Equal(2000, failed.Error.Length);
        Assert.Equal(new string('x', 2000), failed.Error);
    }

    [Fact]
    public async Task ExecuteAsync_WhenMarkSentFails_StillProcessesRemainingMessages()
    {
        var first = CreateEmail("first@example.com");
        var second = CreateEmail("second@example.com");

        var sendCount = new AsyncCounter(2);
        var markedSent = new AsyncCounter(1); // только второй MarkSent доходит до успеха

        var repoMock = CreateRepoMock(
            QueueOf(new[] { first, second }),
            markSentCounter: markedSent);

        // Переопределяем для first: MarkSent падает.
        repoMock
            .Setup(r => r.MarkSentAsync(
                first.Id, It.IsAny<string>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("MarkSent failed"));

        var sessionMock = CreateSessionMock(sendCounter: sendCount);
        var senderMock = CreateSenderMock(sessionMock);

        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunAsync(dispatcher, Task.WhenAll(
            sendCount.WaitAsync(),
            markedSent.WaitAsync()));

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
        var disposed = new AsyncCounter(1);

        var repoMock = CreateRepoMock(
            QueueOf(new[] { CreateEmail() }));

        var sessionMock = CreateSessionMock();
        sessionMock
            .Setup(s => s.DisposeAsync())
            .Callback(() => disposed.Increment())
            .Returns(ValueTask.CompletedTask);

        var senderMock = CreateSenderMock(sessionMock);
        var dispatcher = CreateDispatcher(repoMock, senderMock);

        await RunAsync(dispatcher, disposed.WaitAsync());

        sessionMock.Verify(s => s.DisposeAsync(), Times.Once);
    }

    #region Helpers

    private static async Task RunAsync(
        EmailDispatcher dispatcher,
        Task condition,
        TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(5);
        using var cts = new CancellationTokenSource(limit);

        await dispatcher.StartAsync(cts.Token);

        try
        {
            var delay = Task.Delay(Timeout.Infinite, cts.Token);
            var winner = await Task.WhenAny(condition, delay);

            if (winner != condition)
                throw new TimeoutException("Condition was not met in time.");

            await condition;
        }
        finally
        {
            cts.Cancel();
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    private static IServiceScopeFactory CreateScopeFactory(
        Mock<IEmailMessageRepository> repoMock)
    {
        var scope = new Mock<IServiceScope>();
        scope
            .Setup(s => s.ServiceProvider.GetService(typeof(IEmailMessageRepository)))
            .Returns(repoMock.Object);

        var factory = new Mock<IServiceScopeFactory>();
        factory
            .Setup(f => f.CreateScope())
            .Returns(scope.Object);

        return factory.Object;
    }

    private static Mock<IEmailMessageRepository> CreateRepoMock(
    Queue<IReadOnlyList<ClaimedEmail>> batches,
    AsyncCounter? markSentCounter = null,
    AsyncCounter? markFailedCounter = null,
    List<MarkFailedCapture>? failedCalls = null)
    {
        var repoMock = new Mock<IEmailMessageRepository>();

        repoMock
            .Setup(r => r.ClaimBatchAsync(
                It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => batches.Count > 0
                ? batches.Dequeue()
                : Array.Empty<ClaimedEmail>());

        var markSentSetup = repoMock
            .Setup(r => r.MarkSentAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()));
        if (markSentCounter is not null)
            markSentSetup.Callback(() => markSentCounter.Increment());
        markSentSetup.ReturnsAsync(1);

        var markFailedSetup = repoMock
            .Setup(r => r.MarkFailedAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<bool>(), It.IsAny<DateTimeOffset?>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()));
        if (markFailedCounter is not null || failedCalls is not null)
        {
            markFailedSetup.Callback<
                Guid, string, string, bool, DateTimeOffset?, DateTimeOffset, CancellationToken>(
                (id, _, error, isFinal, next, _, _) =>
                {
                    failedCalls?.Add(new MarkFailedCapture(id, error, isFinal, next));
                    markFailedCounter?.Increment();
                });
        }
        markFailedSetup.ReturnsAsync(1);

        return repoMock;
    }

    private static Mock<IEmailSendSession> CreateSessionMock(
        AsyncCounter? sendCounter = null)
    {
        var sessionMock = new Mock<IEmailSendSession>();

        var sendSetup = sessionMock
            .Setup(s => s.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()));
        if (sendCounter is not null)
            sendSetup.Callback(() => sendCounter.Increment());
        sendSetup.Returns(Task.CompletedTask);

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
            CreateScopeFactory(repoMock),
            senderMock.Object,
            retryPolicy,
            MockHelper.MockOptions(workerOptions ?? DefaultWorkerOptions),
            clockMock.Object,
            NullLogger<EmailDispatcher>.Instance);
    }

    private static Queue<IReadOnlyList<ClaimedEmail>> QueueOf(
        params ClaimedEmail[][] batches)
    {
        var queue = new Queue<IReadOnlyList<ClaimedEmail>>();
        foreach (var batch in batches)
            queue.Enqueue(batch);
        return queue;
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

    /// <summary>
    /// Потокобезопасный счётчик с awaitable-сигналом о достижении target.
    /// Позволяет тестам ждать ровно нужное событие, а не поллить по таймеру.
    /// </summary>
    private sealed class AsyncCounter(int target)
    {
        private readonly TaskCompletionSource _tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _count;

        public Task WaitAsync() => _tcs.Task;

        public void Increment()
        {
            if (Interlocked.Increment(ref _count) >= target)
                _tcs.TrySetResult();
        }
    }

    #endregion
}
