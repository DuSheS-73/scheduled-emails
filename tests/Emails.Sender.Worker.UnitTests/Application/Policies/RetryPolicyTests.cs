using Emails.Sender.Worker.Application.Policies;
using Emails.Sender.Worker.Configuration;
using Moq;
using UnitTests.Helpers;

namespace Emails.Sender.Worker.UnitTests.Application.Policies;

public sealed class RetryPolicyTests
{
    private static readonly DateTimeOffset Now = new(2024, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static (RetryPolicy policy, Mock<TimeProvider> clock) Create(
        int maxAttempts = 5,
        int backoffBaseSeconds = 60,
        int backoffMaxMinutes = 60,
        DateTimeOffset? now = null)
    {
        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(c => c.GetUtcNow()).Returns(now ?? Now);

        var policy = new RetryPolicy(
            MockHelper.MockOptions(new RetryPolicyOptions
            {
                MaxAttempts = maxAttempts,
                BackoffBaseSeconds = backoffBaseSeconds,
                BackoffMaxMinutes = backoffMaxMinutes
            }),
            clockMock.Object);

        return (policy, clockMock);
    }

    [Fact]
    public void MaxAttempts_ReturnsConfiguredValue()
    {
        // Arrange
        var (policy, _) = Create(maxAttempts: 7);

        // Assert
        Assert.Equal(7, policy.MaxAttempts);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(6, 5)]
    [InlineData(0, 0)]
    public void ComputeNextAttempt_WhenAttemptsExhausted_ReturnsNull(
        int attemptsMade,
        int maxAttempts)
    {
        // Arrange
        var (policy, _) = Create(maxAttempts: maxAttempts);

        // Act
        var nextAttempt = policy.ComputeNextAttempt(attemptsMade, maxAttempts);

        // Assert
        Assert.Null(nextAttempt);
    }

    [Fact]
    public void ComputeNextAttempt_WhenAttemptsRemain_ReturnsTimeAfterNow()
    {
        // Arrange
        var (policy, _) = Create();

        // Act
        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 1, maxAttempts: 5);

        // Assert
        Assert.NotNull(nextAttempt);
        Assert.True(nextAttempt.Value > Now);
    }

    [Fact]
    public void ComputeNextAttempt_FirstAttempt_UsesBaseDelayWithJitter()
    {
        // Arrange
        var (policy, _) = Create(maxAttempts: 5, backoffBaseSeconds: 60);

        // Act
        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 1, maxAttempts: 5);

        // Assert
        Assert.NotNull(nextAttempt);

        // 60 sec * jitter [0.8; 1.2)
        var seconds = (nextAttempt.Value - Now).TotalSeconds;
        Assert.InRange(seconds, 48d, 72.0001d);
    }

    [Fact]
    public void ComputeNextAttempt_SecondAttempt_AppliesExponentialBackoff()
    {
        // Arrange
        var (policy, _) = Create(maxAttempts: 5, backoffBaseSeconds: 60);

        // Act
        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 2, maxAttempts: 5);

        // Assert
        Assert.NotNull(nextAttempt);

        // 120 sec * jitter [0.8; 1.2)
        var seconds = (nextAttempt.Value - Now).TotalSeconds;
        Assert.InRange(seconds, 96d, 144.0001d);
    }

    [Fact]
    public void ComputeNextAttempt_CapsDelayByBackoffMaxMinutes()
    {
        // Arrange
        var (policy, _) = Create(
            maxAttempts: 20,
            backoffBaseSeconds: 60,
            backoffMaxMinutes: 5);

        // Act
        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 10, maxAttempts: 20);

        // Assert
        Assert.NotNull(nextAttempt);

        // max = 5 min = 300 sec, jitter [0.8; 1.2)
        var seconds = (nextAttempt.Value - Now).TotalSeconds;
        Assert.InRange(seconds, 240d, 360.0001d);
    }

    [Fact]
    public void ComputeNextAttempt_UsesTimeProviderClock()
    {
        // Arrange
        var customNow = new DateTimeOffset(2030, 5, 10, 8, 30, 0, TimeSpan.Zero);
        var (policy, clockMock) = Create(now: customNow);

        // Act
        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 1, maxAttempts: 5);

        // Assert
        Assert.NotNull(nextAttempt);
        Assert.True(nextAttempt.Value > customNow);
        Assert.InRange((nextAttempt.Value - customNow).TotalSeconds, 48d, 72.0001d);
        clockMock.Verify(c => c.GetUtcNow(), Times.AtLeastOnce);
    }
}
