using ASTER.Workstation.Core.Interfaces;
using ASTER.Workstation.Core.Models;
using ASTER.Workstation.Core.Services;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AiModelHubTests
{
    [Fact]
    public async Task DiscoverModelsAsync_CombinesCatalogsFromRegisteredProviders()
    {
        var hub = new AiModelHub(new IAiModelProvider[]
        {
            new StubProvider("local-a", "model-a"),
            new StubProvider("local-b", "model-b")
        });

        var catalog = await hub.DiscoverModelsAsync();

        Assert.Equal(2, catalog.Count);
        Assert.Contains(catalog, model => model.ProviderId == "local-a" && model.ModelId == "model-a");
        Assert.Contains(catalog, model => model.ProviderId == "local-b" && model.ModelId == "model-b");
    }

    [Fact]
    public async Task CheckProvidersAsync_ReturnsHealthForEveryProvider()
    {
        var hub = new AiModelHub(new IAiModelProvider[]
        {
            new StubProvider("local-a", "model-a"),
            new StubProvider("local-b", "model-b")
        });

        var health = await hub.CheckProvidersAsync();

        Assert.Equal(2, health.Count);
        Assert.All(health, item => Assert.True(item.IsAvailable));
    }

    [Fact]
    public async Task SendChatAsync_DelegatesToRequestedProvider()
    {
        var hub = new AiModelHub(new IAiModelProvider[]
        {
            new StubProvider("local-a", "model-a"),
            new StubProvider("local-b", "model-b")
        });

        var response = await hub.SendChatAsync(
            "LOCAL-B",
            new AiModelChatRequest("model-b", new[] { new AiModelChatMessage("user", "hello") }));

        Assert.Equal("local-b", response.ProviderId);
        Assert.Equal("model-b", response.ModelId);
        Assert.Equal("response from local-b", response.Content);
    }

    [Fact]
    public void Constructor_RejectsDuplicateProviderIdentifiers()
    {
        Assert.Throws<InvalidOperationException>(() => new AiModelHub(new IAiModelProvider[]
        {
            new StubProvider("same", "model-a"),
            new StubProvider("SAME", "model-b")
        }));
    }

    [Fact]
    public void Registry_ReturnsFalseForUnknownProvider()
    {
        var registry = new AiModelProviderRegistry(new[] { new StubProvider("local", "model") });

        Assert.False(registry.TryGetProvider("missing", out var provider));
        Assert.Null(provider);
        Assert.Throws<KeyNotFoundException>(() => registry.GetRequiredProvider("missing"));
    }

    private sealed class StubProvider(string providerId, string modelId) : IAiModelProvider
    {
        public string ProviderId { get; } = providerId;

        public Task<AiModelProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiModelProviderHealth(ProviderId, true, "test", DateTimeOffset.UtcNow));

        public Task<IReadOnlyList<AiModelDescriptor>> GetModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AiModelDescriptor>>(new[]
            {
                new AiModelDescriptor(
                    ProviderId, modelId, modelId,
                    AiModelCapability.Chat | AiModelCapability.TextGeneration)
            });

        public Task<AiModelChatResponse> SendChatAsync(
            AiModelChatRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiModelChatResponse(
                ProviderId, request.ModelId, $"response from {ProviderId}", DateTimeOffset.UtcNow));
    }
}
