using Emails.Sender.Worker.Contracts;

namespace Emails.Sender.Worker.Domain.Repositories;

public interface IEmailMessageRepository
{
    Task<IReadOnlyList<ClaimedEmail>> ClaimBatchAsync(
        int limit, string workerId, TimeSpan lease, DateTimeOffset now, CancellationToken ct);

    Task<int> MarkSentAsync(Guid id, string workerId, DateTimeOffset now, CancellationToken ct);

    Task<int> MarkFailedAsync(Guid id, string workerId, string error, bool isFinal,
        DateTimeOffset? nextAttemptAt, DateTimeOffset now, CancellationToken ct);
}
