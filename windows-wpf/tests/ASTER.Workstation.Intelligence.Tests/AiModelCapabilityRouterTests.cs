using ASTER.Workstation.Core.Models;
using ASTER.Workstation.Core.Services;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AiModelCapabilityRouterTests
{
    [Fact]
    public void Select_PicksInstalledModelWithRequiredCapabilities()
    {
        var models = new[]
        {
            Model("ollama", "qwen3:1.7b", AiModelCapability.Chat | AiModelCapability.TextGeneration),
            Model("ollama", "qwen2.5-coder:3b",
                AiModelCapability.Chat | AiModelCapability.TextGeneration | AiModelCapability.CodeGeneration)
        };

        var result = AiModelCapabilityRouter.Select(
            models, AiModelCapability.CodeGeneration, 8L * GiB);

        Assert.NotNull(result);
        Assert.Equal("qwen2.5-coder:3b", result.Model.ModelId);
    }

    [Fact]
    public void Select_UsesPreferenceOnlyAmongCapableModels()
    {
        var models = new[]
        {
            Model("ollama", "qwen2.5-coder:3b",
                AiModelCapability.Chat | AiModelCapability.CodeGeneration),
            Model("local", "code-specialist",
                AiModelCapability.Chat | AiModelCapability.CodeGeneration)
        };

        var result = AiModelCapabilityRouter.Select(
            models,
            AiModelCapability.CodeGeneration,
            8L * GiB,
            preferredProviderId: "local",
            preferredModelId: "code-specialist");

        Assert.NotNull(result);
        Assert.Equal("code-specialist", result.Model.ModelId);
    }

    [Fact]
    public void Select_ExcludesUnloadedModelsWhenMemoryIsBelowSafetyFloor()
    {
        var models = new[]
        {
            Model("ollama", "qwen2.5-coder:3b",
                AiModelCapability.Chat | AiModelCapability.CodeGeneration,
                isLoaded: false),
            Model("ollama", "small-code-model",
                AiModelCapability.Chat | AiModelCapability.CodeGeneration,
                isLoaded: true)
        };

        var result = AiModelCapabilityRouter.Select(
            models,
            AiModelCapability.CodeGeneration,
            availableMemoryBytes: 2L * GiB,
            minimumAvailableMemoryBytes: 6L * GiB);

        Assert.NotNull(result);
        Assert.Equal("small-code-model", result.Model.ModelId);
    }

    [Fact]
    public void Select_ReturnsNullWhenNoLoadedCapableModelFitsLowMemoryPolicy()
    {
        var models = new[]
        {
            Model("ollama", "qwen2.5-coder:3b",
                AiModelCapability.Chat | AiModelCapability.CodeGeneration,
                isLoaded: null)
        };

        var result = AiModelCapabilityRouter.Select(
            models,
            AiModelCapability.CodeGeneration,
            availableMemoryBytes: 2L * GiB,
            minimumAvailableMemoryBytes: 6L * GiB);

        Assert.Null(result);
    }

    [Fact]
    public void Select_RejectsUninstalledModel()
    {
        var model = Model("ollama", "offline-coder",
            AiModelCapability.CodeGeneration,
            isInstalled: false);

        var result = AiModelCapabilityRouter.Select(
            new[] { model }, AiModelCapability.CodeGeneration, 8L * GiB);

        Assert.Null(result);
    }

    [Fact]
    public void Select_RequiresAtLeastOneCapability()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AiModelCapabilityRouter.Select(
                Array.Empty<AiModelDescriptor>(),
                AiModelCapability.None,
                8L * GiB));
    }

    private const long GiB = 1024L * 1024 * 1024;

    private static AiModelDescriptor Model(
        string provider,
        string name,
        AiModelCapability capabilities,
        bool isInstalled = true,
        bool? isLoaded = null) =>
        new(provider, name, name, capabilities, isInstalled, isLoaded);
}
