namespace Emails.Sender.Worker.Contracts;

public sealed record ClaimedEmail(
    Guid Id,
    string Recipient,
    string Body,
    int AttemptsMade,       // = attempts ПОСЛЕ инкремента на claim (1-based)
    DateTimeOffset ScheduledAt);