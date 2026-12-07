using Emails.Sender.Worker.Contracts;
using Emails.Sender.Worker.Domain.Repositories;
using Emails.Sender.Worker.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Emails.Sender.Worker.Infrastructure.Repositories;

public sealed class EmailMessageRepository(EmailSenderDbContext db) : IEmailMessageRepository
{
    public async Task<IReadOnlyList<ClaimedEmail>> ClaimBatchAsync(int limit, string workerId, TimeSpan lease, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // 1) SELECT ... FOR UPDATE SKIP LOCKED
        var ids = await db.Database
            .SqlQuery<Guid>($"""
                SELECT id FROM email_messages
                WHERE next_attempt_at <= {now}
                  AND status IN (0, 1)
                  AND (locked_until IS NULL OR locked_until < {now})
                ORDER BY next_attempt_at
                LIMIT {limit}
                FOR UPDATE SKIP LOCKED
            """)
            .ToListAsync(ct);

        if (ids.Count == 0)
        {
            await tx.CommitAsync(ct);
            return [];
        }

        var leaseUntil = now + lease;

        // 2) Атомарно переводим в Sending и фиксируем аренду
        await db.Database.ExecuteSqlAsync($"""
            UPDATE email_messages
               SET status       = 1,
                   locked_by    = {workerId},
                   locked_until = {leaseUntil},
                   attempts     = attempts + 1,
                   updated_at   = {now}
             WHERE id = ANY({ids.ToArray()})
         """, ct);

        // 3) Перечитываем для отправки (recipient/body/attempts после инкремента)
        var claimed = await db.Database.SqlQuery<ClaimedEmail>($"""
            SELECT id                          AS "Id",
                   recipient                   AS "Recipient",
                   body                        AS "Body",
                   attempts                    AS "AttemptsMade",
                   scheduled_at                AS "ScheduledAt"
              FROM email_messages
             WHERE id = ANY({ids.ToArray()})
        """).ToListAsync(ct);

        await tx.CommitAsync(ct); // коммитим ДО отправки — не держим DB-локи во время SMTP
        return claimed;
    }

    public Task MarkFailedAsync(Guid id, string workerId, string error, bool isFinal, DateTimeOffset? nextAttemptAt, DateTimeOffset now, CancellationToken ct)
    {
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

    public Task MarkSentAsync(Guid id, string workerId, DateTimeOffset now, CancellationToken ct)
    {
        return db.Database.ExecuteSqlAsync($"""
            UPDATE email_messages
               SET status = 2, locked_by = NULL, locked_until = NULL, updated_at = {now}
             WHERE id = {id} AND locked_by = {workerId} AND status = 1
        """, ct);
    }
}
