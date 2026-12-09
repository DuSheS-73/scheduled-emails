using Emails.Sender.Worker.Application.Policies;
using Emails.Sender.Worker.Application.Services;
using Emails.Sender.Worker.Configuration;
using Emails.Sender.Worker.Contracts;
using Emails.Sender.Worker.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Emails.Sender.Worker;

public sealed class EmailDispatcher(
    IServiceScopeFactory scopeFactory,
    IEmailSenderService senderService,
    RetryPolicy retryPolicy,
    IOptions<WorkerOptions> options,
    TimeProvider clock,
    ILogger<EmailDispatcher> logger) : BackgroundService
{
    private readonly WorkerOptions _o = options.Value;
    private readonly string _workerId = BuildWorkerId();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        logger.LogInformation("EmailDispatcher started, workerId={WorkerId}", _workerId);

        while (!ct.IsCancellationRequested)
        {
            try { await RunCycleAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Cycle failed"); }

            try { await Task.Delay(TimeSpan.FromSeconds(_o.PollIntervalSeconds), ct); }
            catch (OperationCanceledException) { break; }
        }

        logger.LogInformation("EmailDispatcher stopped");
    }

    private async Task RunCycleAsync(CancellationToken ct)
    {
        for (var i = 0; i < _o.MaxBatchesPerCycle && !ct.IsCancellationRequested; i++)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEmailMessageRepository>();

            var lease = TimeSpan.FromMinutes(_o.LeaseDurationMinutes);
            var batch = await repository.ClaimBatchAsync(
                _o.BatchSize, _workerId, lease, clock.GetUtcNow(), ct);

            if (batch.Count == 0)
                return;

            await ProcessBatchAsync(repository, batch, ct);

            if (batch.Count < _o.BatchSize)
                return;  // хвост — больше нечего брать
        }
    }

    private async Task ProcessBatchAsync(IEmailMessageRepository repository, IReadOnlyList<ClaimedEmail> batch, CancellationToken ct)
    {
        IEmailSendSession? session = null;
        try
        {
            session = await senderService.OpenSessionAsync(ct);

            foreach (var msg in batch)
            {
                if (ct.IsCancellationRequested) break;
                await SendOneAsync(repository, session, msg, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Не удалось открыть сессию — все письма батча уйдут в retry с backoff
            logger.LogError(ex, "SMTP session failed, batch of {Count} requeued", batch.Count);
            foreach (var msg in batch)
                await SafeMarkFailedAsync(repository, msg.Id, ex.Message, msg.AttemptsMade, ct);
        }
        finally
        {
            if (session is not null) await session.DisposeAsync();
        }
    }

    private async Task SendOneAsync(IEmailMessageRepository repository, IEmailSendSession session, ClaimedEmail msg, CancellationToken ct)
    {
        try
        {
            await session.SendAsync(msg.Recipient, msg.Body, ct);

            var updated = await TryMarkSentAsync(repository, msg.Id, ct);
            if (!updated)
                logger.LogWarning(
                    "Sent but failed to persist status (lease stolen?), id={Id} recipient={Recipient}",
                    msg.Id, msg.Recipient);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex,
                "Send failed, id={Id}, attempt={Attempt}/{Max}",
                msg.Id, msg.AttemptsMade, retryPolicy.MaxAttempts);

            await SafeMarkFailedAsync(repository, msg.Id, ex.Message, msg.AttemptsMade, ct);
        }
    }

    private async Task SafeMarkFailedAsync(IEmailMessageRepository repository, Guid id, string error, int attemptsMade, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        var nextAttempt = retryPolicy.ComputeNextAttempt(attemptsMade);
        var isFinal = nextAttempt is null;

        try
        {
            await repository.MarkFailedAsync(id, _workerId, Truncate(error, 2000),
                isFinal, nextAttempt, clock.GetUtcNow(), ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to persist failure for id={Id}", id);
        }
    }

    private async Task<bool> TryMarkSentAsync(IEmailMessageRepository repository, Guid id, CancellationToken ct)
    {
        try
        {
            var rows = await repository.MarkSentAsync(id, _workerId, clock.GetUtcNow(), ct);

            if (rows == 0)
            {
                logger.LogWarning("Sent but lease stolen, duplicate may have been sent, id={Id}", id);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to persist success for id={Id}", id);
            return false;
        }
    }

    private static string BuildWorkerId()
    {
        var pod = Environment.GetEnvironmentVariable("POD_NAME");
        var id = !string.IsNullOrWhiteSpace(pod)
            ? pod
            : $"{Environment.MachineName}:{Environment.ProcessId}";
        return id.Length > 64 ? id[..64] : id;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max];
}
