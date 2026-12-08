using Microsoft.Extensions.Options;
using Moq;

namespace UnitTests.Helpers;

public static class MockHelper
{
    public static IOptions<T> MockOptions<T>(T value) where T : class
    {
        var mock = new Mock<IOptions<T>>();
        mock.SetupGet(o => o.Value).Returns(value);
        return mock.Object;
    }
}
