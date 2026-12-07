using Domain.Exceptions;
using Domain.Helpers;
using Emails.Write.Api.Domain.ValueObjects;

namespace Emails.Write.Api.UnitTests.Domain.ValueObjects;

public sealed class EmailBodyTests
{
    [Fact]
    public void Constructor_ShouldTrimBody()
    {
        // Act
        var body = new EmailBody("  Hello world  ");

        // Assert
        Assert.Equal("Hello world", body.Value);
        Assert.Equal("Hello world", body.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WhenEmptyOrWhitespace_ShouldThrowDomainException(string value)
    {
        // Act
        // Assert
        Assert.Throws<DomainException>(() => new EmailBody(value));
    }

    [Fact]
    public void Constructor_WhenNull_ShouldThrowDomainException()
    {
        // Act
        // Assert
        Assert.Throws<DomainException>(() => new EmailBody(null!));
    }

    [Fact]
    public void Constructor_WhenBodyLongerThanMaxLength_ShouldThrowDomainException()
    {
        // Arrange
        var value = new string('x', DomainConstValues.EMAIL_BODY_MAX_LENGTH + 1);

        // Act
        // Assert
        var ex = Assert.Throws<DomainException>(() => new EmailBody(value));

        Assert.Equal(
            $"Body must be at most {DomainConstValues.EMAIL_BODY_MAX_LENGTH} characters.",
            ex.Message);
    }

    [Fact]
    public void Constructor_WhenExactlyMaxLength_ShouldNotThrow()
    {
        // Arrange
        var value = new string('x', DomainConstValues.EMAIL_BODY_MAX_LENGTH);

        // Act
        var body = new EmailBody(value);

        // Assert
        Assert.Equal(DomainConstValues.EMAIL_BODY_MAX_LENGTH, body.Value.Length);
    }
}