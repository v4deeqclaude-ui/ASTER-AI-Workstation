using System.Net;
using System.Text;
using ASTER.Workstation.App;
using ASTER.Workstation.Core.Models;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class OllamaModelProviderTests
{
    [Fact]
    public async Task CheckHealthAsync_ReportsOllamaVersion()
    {
        using var http = new HttpClient(new RoutingHandler(request =>
        {
            Assert.Equal("/api/version", request.RequestUri!.AbsolutePath);
            return Json(HttpStatusCode.OK, """{"version":"0.40.19"}""");
        }));
        var provider = new OllamaModelProvider("http://localhost:11434", http);

        var health = await provider.CheckHealthAsync();

        Assert.True(health.IsAvailable);
        Assert.Equal("ollama", health.ProviderId);
        Assert.Equal("0.40.19", health.Version);
    }

    [Fact]
    public async Task GetModelsAsync_MapsInstalledAndLoadedStateAndCapabilities()
    {
        using var http = new HttpClient(new RoutingHandler(request =>
        {
            return request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json(HttpStatusCode.OK,
                    """{"models":[{"name":"qwen3.5:4b"},{"name":"qwen2.5-coder:3b"},{"name":"gemma3:4b"}]}"""),
                "/api/ps" => Json(HttpStatusCode.OK,
                    """{"models":[{"name":"qwen3.5:4b","size":2048}]}"""),
                _ => throw new InvalidOperationException("Unexpected endpoint.")
            };
        }));
        var lifecycle = new AsterModelLifecycleService(http);
        var provider = new OllamaModelProvider("http://localhost:11434", http, lifecycle);

        var models = await provider.GetModelsAsync();

        var reasoning = Assert.Single(models, model => model.ModelId == "qwen3.5:4b");
        Assert.True(reasoning.IsLoaded);
        Assert.Equal(2048, reasoning.LoadedMemoryBytes);
        Assert.True(reasoning.Capabilities.HasFlag(AiModelCapability.Reasoning));

        var coding = Assert.Single(models, model => model.ModelId == "qwen2.5-coder:3b");
        Assert.True(coding.Capabilities.HasFlag(AiModelCapability.CodeGeneration));

        var vision = Assert.Single(models, model => model.ModelId == "gemma3:4b");
        Assert.True(vision.Capabilities.HasFlag(AiModelCapability.Vision));
    }

    [Fact]
    public async Task SendChatAsync_UsesProviderContractAndReturnsAssistantText()
    {
        string? capturedBody = null;
        using var http = new HttpClient(new RoutingHandler(async request =>
        {
            Assert.Equal("/api/chat", request.RequestUri!.AbsolutePath);
            capturedBody = await request.Content!.ReadAsStringAsync();
            return Json(HttpStatusCode.OK,
                """{"message":{"content":"ASTER отвечает через адаптер."},"done":true,"eval_count":12,"eval_duration":1000000000}""");
        }));
        var lifecycle = new AsterModelLifecycleService(http);
        var provider = new OllamaModelProvider("http://localhost:11434", http, lifecycle);

        var response = await provider.SendChatAsync(new AiModelChatRequest(
            "qwen3:1.7b",
            new[] { new AiModelChatMessage("user", "Привет") },
            MaxOutputTokens: 128,
            EnableReasoning: false));

        Assert.Equal("ollama", response.ProviderId);
        Assert.Equal("qwen3:1.7b", response.ModelId);
        Assert.Equal("ASTER отвечает через адаптер.", response.Content);
        Assert.Contains("\"num_predict\":128", capturedBody);
        Assert.Contains("\"think\":false", capturedBody);
    }

    [Fact]
    public async Task SendChatAsync_RejectsEmptyMessageListBeforeNetworkCall()
    {
        using var http = new HttpClient(new RoutingHandler(_ =>
            throw new Xunit.Sdk.XunitException("No HTTP request expected.")));
        var provider = new OllamaModelProvider("http://localhost:11434", http);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.SendChatAsync(new AiModelChatRequest("qwen3:1.7b", Array.Empty<AiModelChatMessage>())));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class RoutingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => handler(request);
    }

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
