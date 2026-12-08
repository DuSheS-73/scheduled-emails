//using System;
//using System.Collections.Generic;
//using System.Text;

//namespace Emails.Sender.Worker.UnitTests.Application.Policies;

//public sealed class RetryPolicyTests
//{
//    private static readonly DateTimeOffset Now =
//        new(2024, 1, 1, 12, 0, 0, TimeSpan.Zero);

//    private static RetryPolicy Create(
//        int maxAttempts = 5,
//        int backoffBaseSeconds = 60,
//        int backoffMaxMinutes = 60)
//    {
//        var clock = new FixedTimeProvider(Now);

//        return new RetryPolicy(
//            Options.Create(new RetryPolicyOptions
//            {
//                MaxAttempts = maxAttempts,
//                BackoffBaseSeconds = backoffBaseSeconds,
//                BackoffMaxMinutes = backoffMaxMinutes
//            }),
//            clock);
//    }

//    [Fact]
//    public void MaxAttempts_ReturnsConfiguredValue()
//    {
//        var policy = Create(maxAttempts: 7);

//        Assert.Equal(7, policy.MaxAttempts);
//    }

//    [Theory]
//    [InlineData(5, 5)]
//    [InlineData(6, 5)]
//    [InlineData(0, 0)]
//    public void ComputeNextAttempt_WhenAttemptsExhausted_ReturnsNull(
//        int attemptsMade,
//        int maxAttempts)
//    {
//        var policy = Create(maxAttempts);

//        var nextAttempt = policy.ComputeNextAttempt(attemptsMade, maxAttempts);

//        Assert.Null(nextAttempt);
//    }

//    [Fact]
//    public void ComputeNextAttempt_WhenAttemptsRemain_ReturnsTimeAfterNow()
//    {
//        var policy = Create(maxAttempts: 5);

//        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 1, maxAttempts: 5);

//        Assert.NotNull(nextAttempt);
//        Assert.True(nextAttempt.Value > Now);
//    }

//    [Fact]
//    public void ComputeNextAttempt_FirstAttempt_UsesBaseDelayWithJitter()
//    {
//        var policy = Create(maxAttempts: 5, backoffBaseSeconds: 60);

//        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 1, maxAttempts: 5);

//        Assert.NotNull(nextAttempt);

//        var seconds = (nextAttempt.Value - Now).TotalSeconds;

//        // 60 sec * jitter [0.8; 1.2)
//        Assert.InRange(seconds, 48d, 72.0001d);
//    }

//    [Fact]
//    public void ComputeNextAttempt_SecondAttempt_AppliesExponentialBackoff()
//    {
//        var policy = Create(maxAttempts: 5, backoffBaseSeconds: 60);

//        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 2, maxAttempts: 5);

//        Assert.NotNull(nextAttempt);

//        var seconds = (nextAttempt.Value - Now).TotalSeconds;

//        // 120 sec * jitter [0.8; 1.2)
//        Assert.InRange(seconds, 96d, 144.0001d);
//    }

//    [Fact]
//    public void ComputeNextAttempt_CapsDelayByBackoffMaxMinutes()
//    {
//        var policy = Create(
//            maxAttempts: 20,
//            backoffBaseSeconds: 60,
//            backoffMaxMinutes: 5);

//        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 10, maxAttempts: 20);

//        Assert.NotNull(nextAttempt);

//        var seconds = (nextAttempt.Value - Now).TotalSeconds;

//        // max = 5 min = 300 sec, jitter [0.8; 1.2)
//        Assert.InRange(seconds, 240d, 360.0001d);
//    }

//    [Fact]
//    public void ComputeNextAttempt_UsesTimeProviderClock()
//    {
//        var customNow = new DateTimeOffset(2030, 5, 10, 8, 30, 0, TimeSpan.Zero);
//        var clock = new FixedTimeProvider(customNow);
//        var policy = new RetryPolicy(
//            Options.Create(new RetryPolicyOptions
//            {
//                MaxAttempts = 5,
//                BackoffBaseSeconds = 60,
//                BackoffMaxMinutes = 60
//            }),
//            clock);

//        var nextAttempt = policy.ComputeNextAttempt(attemptsMade: 1, maxAttempts: 5);

//        Assert.NotNull(nextAttempt);
//        Assert.True(nextAttempt.Value > customNow);
//        Assert.InRange(
//            (nextAttempt.Value - customNow).TotalSeconds,
//            48d,
//            72.0001d);
//    }
//}