using Domain.Exceptions;
using Domain.ValueObjects;

namespace Emails.Write.Api.Domain.ValueObjects;

public sealed record EmailAddress : BaseValueObject
{
    private EmailAddress(string value) => Value = value;

    public string Value { get; } = default!;

    public static EmailAddress Create(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new DomainException("Recipient email is required.");

        var trimmed = raw.Trim();

        if (trimmed.Length > EmailsWriteApiDomainConstValues.EMAIL_ADDRESS_MAX_LENGTH)
            throw new DomainException($"Recipient email must be at most {EmailsWriteApiDomainConstValues.EMAIL_ADDRESS_MAX_LENGTH} characters.");

        if (!EmailsWriteApiDomainConstValues.EMAIL_ADDRESS_PATTERN.IsMatch(trimmed))
            throw new DomainException("Recipient email has invalid format.");

        // by design, most providers case-insensitive
        return new EmailAddress(trimmed.ToLowerInvariant());
    }

    public override string ToString() => Value;
}
