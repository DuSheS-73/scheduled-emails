namespace Emails.Sender.Worker.Configuration;

public sealed class RetryPolicyOptions
{
    public int MaxAttempts { get; init; } = 5;
    public int BackoffBaseSeconds { get; init; } = 60;
    public int BackoffMaxMinutes { get; init; } = 60;
}
