using Domain.Exceptions;
using Emails.Write.Api.Domain;
using Emails.Write.Api.Domain.ValueObjects;

namespace Emails.Write.Api.UnitTests.Domain.ValueObjects;

public sealed class EmailBodyTests
{
    [Fact]
    public void Create_ShouldTrimBody()
    {
        // Act
        var body = EmailBody.Create("  Hello world  ");

        // Assert
        Assert.Equal("Hello world", body.Value);
        Assert.Equal("Hello world", body.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WhenEmptyOrWhitespace_ShouldThrowDomainException(string value)
    {
        // Act + Assert
        Assert.Throws<DomainException>(() => EmailBody.Create(value));
    }

    [Fact]
    public void Create_WhenNull_ShouldThrowDomainException()
    {
        // Act + Assert
        Assert.Throws<DomainException>(() => EmailBody.Create(null!));
    }

    [Fact]
    public void Create_WhenBodyLongerThanMaxLength_ShouldThrowDomainException()
    {
        // Arrange
        var value = new string('x', EmailsWriteApiDomainConstValues.EMAIL_BODY_MAX_LENGTH + 1);

        // Act + Assert
        var ex = Assert.Throws<DomainException>(() => EmailBody.Create(value));

        Assert.Equal(
            $"Body must be at most {EmailsWriteApiDomainConstValues.EMAIL_BODY_MAX_LENGTH} characters.",
            ex.Message);
    }

    [Fact]
    public void Create_WhenExactlyMaxLength_ShouldNotThrow()
    {
        // Arrange
        var value = new string('x', EmailsWriteApiDomainConstValues.EMAIL_BODY_MAX_LENGTH);

        // Act
        var body = EmailBody.Create(value);

        // Assert
        Assert.Equal(EmailsWriteApiDomainConstValues.EMAIL_BODY_MAX_LENGTH, body.Value.Length);
    }
}