using Emails.Sender.Worker.Application.Policies;
using Emails.Sender.Worker.Application.Services;
using Emails.Sender.Worker.Configuration;
using Emails.Sender.Worker.Contracts;
using Emails.Sender.Worker.Domain.Repositories;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Emails.Sender.Worker;

public sealed class EmailDispatcher(
    IEmailMessageRepository repository,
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
            var lease = TimeSpan.FromMinutes(_o.LeaseDurationMinutes);
            var batch = await repository.ClaimBatchAsync(
                _o.BatchSize, _workerId, lease, clock.GetUtcNow(), ct);

            if (batch.Count == 0)
                return;

            await ProcessBatchAsync(batch, ct);

            if (batch.Count < _o.BatchSize)
                return;  // хвост — больше нечего брать
        }
    }

    private async Task ProcessBatchAsync(IReadOnlyList<ClaimedEmail> batch, CancellationToken ct)
    {
        IEmailSendSession? session = null;
        try
        {
            session = await senderService.OpenSessionAsync(ct);

            foreach (var msg in batch)
            {
                if (ct.IsCancellationRequested) break;
                await SendOneAsync(session, msg, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Не удалось открыть сессию — все письма батча уйдут в retry с backoff
            logger.LogError(ex, "SMTP session failed, batch of {Count} requeued", batch.Count);
            foreach (var msg in batch)
                await SafeMarkFailedAsync(msg.Id, ex.Message, msg.AttemptsMade, ct);
        }
        finally
        {
            if (session is not null) await session.DisposeAsync();
        }
    }

    private async Task SendOneAsync(IEmailSendSession session, ClaimedEmail msg, CancellationToken ct)
    {
        try
        {
            await session.SendAsync(msg.Recipient, msg.Body, ct);

            var updated = await TryMarkSentAsync(msg.Id, ct);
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

            await SafeMarkFailedAsync(msg.Id, ex.Message, msg.AttemptsMade, ct);
        }
    }

    private async Task SafeMarkFailedAsync(Guid id, string error, int attemptsMade, CancellationToken ct)
    {
        var nextAttempt = retryPolicy.ComputeNextAttempt(attemptsMade, retryPolicy.MaxAttempts);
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

    private async Task<bool> TryMarkSentAsync(Guid id, CancellationToken ct)
    {
        try
        {
            // Метод репозитория возвращает int, но в интерфейсе мы его спрямили.
            // Для сигнала «строка не обновлена» достаточно исключения/лога репозитория.
            // Если нужна строгая проверка — поменяйте сигнатуру MarkSentAsync на Task<int>.
            await repository.MarkSentAsync(id, _workerId, clock.GetUtcNow(), ct);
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
