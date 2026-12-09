using Domain.Exceptions;
using Domain.ValueObjects;

namespace Emails.Write.Api.Domain.ValueObjects;

public sealed record EmailBody : BaseValueObject
{
    private EmailBody(string value) => Value = value;

    public string Value { get; } = default!;

    public static EmailBody Create(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new DomainException("Body is required.");

        var trimmed = raw.Trim();

        if (trimmed.Length > EmailsWriteApiDomainConstValues.EMAIL_BODY_MAX_LENGTH)
            throw new DomainException($"Body must be at most {EmailsWriteApiDomainConstValues.EMAIL_BODY_MAX_LENGTH} characters.");

        return new EmailBody(trimmed);
    }

    public override string ToString() => Value;
}
