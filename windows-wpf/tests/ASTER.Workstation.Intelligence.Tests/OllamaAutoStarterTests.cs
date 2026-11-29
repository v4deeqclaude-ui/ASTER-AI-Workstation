using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class OllamaAutoStarterTests
{
    [Theory]
    [InlineData("http://localhost:11434", true, 11434)]
    [InlineData("http://127.0.0.1:11434", true, 11434)]
    [InlineData("http://[::1]:11434", true, 11434)]
    [InlineData("https://localhost:12443", true, 12443)]
    [InlineData("http://192.168.1.25:11434", false, 0)]
    [InlineData("http://0.0.0.0:11434", false, 0)]
    [InlineData("not-a-url", false, 0)]
    [InlineData("http://localhost:80", false, 0)]
    public void IsAllowedLoopbackEndpoint_OnlyAllowsSafeLoopbackAddresses(
        string endpoint, bool expected, int expectedPort)
    {
        var actual = OllamaAutoStarter.IsAllowedLoopbackEndpoint(endpoint, out var port);

        Assert.Equal(expected, actual);
        Assert.Equal(expectedPort, port);
    }

    [Fact]
    public async Task TryStartAsync_DoesNotLaunchForRemoteEndpoint()
    {
        var result = await OllamaAutoStarter.TryStartAsync("http://192.168.1.25:11434");

        Assert.Equal(OllamaAutoStartStatus.NotLocal, result.Status);
    }
}
