using Domain.Exceptions;
using Emails.Write.Api.Domain;
using Emails.Write.Api.Domain.ValueObjects;

namespace Emails.Write.Api.UnitTests.Domain.ValueObjects;

public sealed class EmailAddressTests
{
    [Theory]
    [InlineData(" User@Example.COM ", "user@example.com")]
    [InlineData("USER+tag@Sub.Example.com", "user+tag@sub.example.com")]
    public void Create_ShouldTrimAndLowercase(string input, string expected)
    {
        // Act
        var email = EmailAddress.Create(input);

        // Assert
        Assert.Equal(expected, email.Value);
        Assert.Equal(expected, email.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    [InlineData("@example.com")]
    [InlineData("user@")]
    [InlineData("user@example")]
    [InlineData("user name@example.com")]
    [InlineData("user@exa mple.com")]
    public void Create_WhenInvalid_ShouldThrowDomainException(string value)
    {
        // Act + Assert
        Assert.Throws<DomainException>(() => EmailAddress.Create(value));
    }

    [Fact]
    public void Create_WhenNull_ShouldThrowDomainException()
    {
        // Act + Assert
        Assert.Throws<DomainException>(() => EmailAddress.Create(null!));
    }

    [Fact]
    public void Create_WhenTooLong_ShouldThrowDomainException()
    {
        // Arrange
        var value = new string('a', EmailsWriteApiDomainConstValues.EMAIL_ADDRESS_MAX_LENGTH) + "@example.com";

        // Act + Assert
        var ex = Assert.Throws<DomainException>(() => EmailAddress.Create(value));

        Assert.Equal(
            $"Recipient email must be at most {EmailsWriteApiDomainConstValues.EMAIL_ADDRESS_MAX_LENGTH} characters.",
            ex.Message);
    }

    [Fact]
    public void Create_WhenExactlyMaxLength_ShouldNotThrow()
    {
        // Arrange
        const string suffix = "@example.com";
        var value = new string('a', EmailsWriteApiDomainConstValues.EMAIL_ADDRESS_MAX_LENGTH - suffix.Length) + suffix;

        // Act
        var email = EmailAddress.Create(value);

        // Assert
        Assert.Equal(value, email.Value);
    }
}
