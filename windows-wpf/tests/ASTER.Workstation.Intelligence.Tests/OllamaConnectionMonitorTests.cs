using System.Net;
using System.Net.Http;
using System.Text;
using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class OllamaConnectionMonitorTests
{
    [Fact]
    public async Task CheckNowAsync_ReportsAvailableWhenSelectedModelExists()
    {
        using var client = CreateClient((request, _) =>
            Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/api/version")
                ? Json(HttpStatusCode.OK, "{\"version\":\"0.13.0\"}")
                : Json(HttpStatusCode.OK, "{\"models\":[{\"name\":\"qwen3:1.7b\"}]}")));
        using var monitor = new OllamaConnectionMonitor(client);

        monitor.UpdateConfiguration("http://localhost:11434", "qwen3:1.7b");
        await monitor.CheckNowAsync();

        Assert.Equal(OllamaConnectionState.Available, monitor.Current.State);
        Assert.True(monitor.Current.ApiAvailable);
        Assert.True(monitor.Current.ModelInstalled);
        Assert.NotNull(monitor.Current.LastSuccessfulCheck);
    }

    [Fact]
    public async Task CheckNowAsync_ReportsMissingModelWithoutMarkingServerOffline()
    {
        using var client = CreateClient((request, _) =>
            Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/api/version")
                ? Json(HttpStatusCode.OK, "{\"version\":\"0.13.0\"}")
                : Json(HttpStatusCode.OK, "{\"models\":[{\"name\":\"llama3.2:1b\"}]}")));
        using var monitor = new OllamaConnectionMonitor(client);

        monitor.UpdateConfiguration("http://localhost:11434", "qwen3:1.7b");
        await monitor.CheckNowAsync();

        Assert.Equal(OllamaConnectionState.ModelMissing, monitor.Current.State);
        Assert.True(monitor.Current.ApiAvailable);
        Assert.False(monitor.Current.ModelInstalled);
    }

    [Fact]
    public async Task CheckNowAsync_ReportsApiErrorWhenVersionEndpointFails()
    {
        using var client = CreateClient((_, _) =>
            Task.FromResult(Json(HttpStatusCode.InternalServerError, "{\"error\":\"broken\"}")));
        using var monitor = new OllamaConnectionMonitor(client);

        monitor.UpdateConfiguration("http://localhost:11434", "qwen3:1.7b");
        await monitor.CheckNowAsync();

        Assert.Equal(OllamaConnectionState.ApiError, monitor.Current.State);
        Assert.False(monitor.Current.ApiAvailable);
    }

    [Fact]
    public async Task CheckNowAsync_RejectsInvalidEndpointWithoutSendingRequest()
    {
        var calls = 0;
        using var client = CreateClient((_, _) =>
        {
            calls++;
            return Task.FromResult(Json(HttpStatusCode.OK, "{}"));
        });
        using var monitor = new OllamaConnectionMonitor(client);

        monitor.UpdateConfiguration("not-a-url", "qwen3:1.7b");
        await monitor.CheckNowAsync();

        Assert.Equal(OllamaConnectionState.ConfigurationError, monitor.Current.State);
        Assert.Equal(0, calls);
    }

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new DelegateHandler(send));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
