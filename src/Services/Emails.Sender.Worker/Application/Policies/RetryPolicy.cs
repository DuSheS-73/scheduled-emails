using Emails.Sender.Worker.Configuration;
using Microsoft.Extensions.Options;

namespace Emails.Sender.Worker.Application.Policies;

public sealed class RetryPolicy(IOptions<RetryPolicyOptions> options, TimeProvider clock)
{
    public int MaxAttempts => options.Value.MaxAttempts;

    /// attemptsMade — сколько попыток уже сделано (1-based, включая только что провалившуюся).
    /// Возвращает null, если попытки исчерпаны.
    public DateTimeOffset? ComputeNextAttempt(int attemptsMade)
    {
        if (attemptsMade >= MaxAttempts)
            return null;

        var exp = Math.Min(
            options.Value.BackoffBaseSeconds * Math.Pow(2, attemptsMade - 1),
            TimeSpan.FromMinutes(options.Value.BackoffMaxMinutes).TotalSeconds);

        // jitter ±20% — разрывает «толпу» одновременных retry
        var jitterFactor = 0.8 + Random.Shared.NextDouble() * 0.4;
        var delay = TimeSpan.FromSeconds(exp * jitterFactor);

        return clock.GetUtcNow() + delay;
    }
}
