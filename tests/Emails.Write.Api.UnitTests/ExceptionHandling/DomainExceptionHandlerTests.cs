using Domain.Exceptions;
using Emails.Write.Api.ExceptionHandling;
using Microsoft.AspNetCore.Http;
using System.Text.Json;

namespace Emails.Write.Api.UnitTests.ExceptionHandling;

public sealed class DomainExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_WhenDomainException_ShouldWriteProblemDetailsAndReturnTrue()
    {
        // Arrange
        var handler = new DomainExceptionHandler();
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/emails/schedule";
        context.Response.Body = new MemoryStream();

        // Act
        var handled = await handler.TryHandleAsync(
            context,
            new DomainException("bad data"),
            CancellationToken.None);

        // Assert
        Assert.True(handled);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);

        context.Response.Body.Position = 0;

        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        var root = document.RootElement;

        // Assert
        Assert.Equal("Domain validation failed", GetProperty(root, "title").GetString());
        Assert.Equal("bad data", GetProperty(root, "detail").GetString());
        Assert.Equal(StatusCodes.Status400BadRequest, GetProperty(root, "status").GetInt32());
        Assert.Equal("/api/emails/schedule", GetProperty(root, "instance").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_WhenNotDomainException_ShouldReturnFalseAndNotWriteResponse()
    {
        // Arrange
        var handler = new DomainExceptionHandler();
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Response.StatusCode = StatusCodes.Status418ImATeapot;

        // Act
        var handled = await handler.TryHandleAsync(
            context,
            new InvalidOperationException("boom"),
            CancellationToken.None);

        // Assert
        Assert.False(handled);
        Assert.Equal(StatusCodes.Status418ImATeapot, context.Response.StatusCode);
        Assert.Equal(0, context.Response.Body.Length);
    }

    private static JsonElement GetProperty(JsonElement root, string name)
    {
        return root
            .EnumerateObject()
            .First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            .Value;
    }
}