using Emails.Write.Api.Domain.Enums;

namespace Emails.Write.Api.UnitTests.Domain.Enums;

public sealed class EmailMessageStatusTests
{
    [Fact]
    public void EmailMessageStatus_NumericValues_AreStable()
    {
        Assert.Equal(0, (short)EmailMessageStatus.Pending);
        Assert.Equal(1, (short)EmailMessageStatus.Sending);
        Assert.Equal(2, (short)EmailMessageStatus.Sent);
        Assert.Equal(3, (short)EmailMessageStatus.Failed);
    }
}
