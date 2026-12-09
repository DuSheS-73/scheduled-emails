using Emails.Write.Api.Domain.Entities;
using Emails.Write.Api.Domain.Repositories;
using Emails.Write.Api.Domain.ValueObjects;

namespace Emails.Write.Api.UseCases.ScheduleEmail;

public sealed class ScheduleEmailHandler(IEmailMessageRepository repository, TimeProvider clock)
{
    public async Task<ScheduleEmailResult> HandleAsync(ScheduleEmailCommand command, CancellationToken ct)
    {
        var recipient = EmailAddress.Create(command.Recipient);
        var body = EmailBody.Create(command.Body);

        var message = EmailMessage.CreateScheduled(recipient, body, command.ScheduledAt, clock.GetUtcNow());

        await repository.AddAsync(message, ct);
        await repository.SaveChangesAsync(ct);

        return new ScheduleEmailResult(message.Id, message.ScheduledAt);
    }
}
