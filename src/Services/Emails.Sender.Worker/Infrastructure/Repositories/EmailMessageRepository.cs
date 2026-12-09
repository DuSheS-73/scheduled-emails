using Emails.Sender.Worker.Contracts;
using Emails.Sender.Worker.Domain.Repositories;
using Emails.Sender.Worker.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Emails.Sender.Worker.Infrastructure.Repositories;

public sealed class EmailMessageRepository(EmailSenderDbContext db) : IEmailMessageRepository
{
    public async Task<IReadOnlyList<ClaimedEmail>> ClaimBatchAsync(int limit, string workerId, TimeSpan lease, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();
        var leaseUntil = now + lease;

        return await db.Database
            .SqlQuery<ClaimedEmail>($"""
            WITH claimed_ids AS (
                SELECT id
                  FROM email_messages
                 WHERE next_attempt_at <= {now}
                   AND status IN (0, 1)
                   AND (locked_until IS NULL OR locked_until < {now})
                 ORDER BY next_attempt_at
                 LIMIT {limit}
                   FOR UPDATE SKIP LOCKED
            )
            UPDATE email_messages m
               SET status       = 1,
                   locked_by    = {workerId},
                   locked_until = {leaseUntil},
                   attempts     = m.attempts + 1,
                   updated_at   = {now}
              FROM claimed_ids c
             WHERE m.id = c.id
            RETURNING m.id           AS "Id",
                      m.recipient    AS "Recipient",
                      m.body         AS "Body",
                      m.attempts     AS "AttemptsMade",
                      m.scheduled_at AS "ScheduledAt";
        """)
        .ToListAsync(ct);
    }

    public Task<int> MarkSentAsync(Guid id, string workerId, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();

        return db.Database.ExecuteSqlAsync($"""
            UPDATE email_messages
               SET status = 2, locked_by = NULL, locked_until = NULL, updated_at = {now}
             WHERE id = {id} AND locked_by = {workerId} AND status = 1
        """, ct);
    }

    public Task<int> MarkFailedAsync(Guid id, string workerId, string error, bool isFinal, DateTimeOffset? nextAttemptAt, DateTimeOffset now, CancellationToken ct)
    {
        now = now.ToUniversalTime();

        return db.Database.ExecuteSqlAsync($"""
            UPDATE email_messages
               SET status          = {(isFinal ? 3 : 0)},
                   locked_by       = NULL,
                   locked_until    = NULL,
                   next_attempt_at = {nextAttemptAt ?? (object)DBNull.Value},
                   last_error      = {error},
                   updated_at      = {now}
             WHERE id = {id} AND locked_by = {workerId} AND status = 1
        """, ct);
    }
}
