using System.Text.RegularExpressions;

namespace Emails.Write.Api.Domain;

public static class EmailsWriteApiDomainConstValues
{
    public static readonly Regex EMAIL_ADDRESS_PATTERN = new(@"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public const int EMAIL_ADDRESS_MAX_LENGTH = 254;
    public const int EMAIL_BODY_MAX_LENGTH = 10_000;
    public const int EMAIL_MAX_FUTURE_DAYS = 365;
}