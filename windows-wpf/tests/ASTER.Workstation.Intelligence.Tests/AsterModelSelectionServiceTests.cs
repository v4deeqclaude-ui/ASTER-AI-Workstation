using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterModelSelectionServiceTests
{
    private const long GiB = 1024L * 1024 * 1024;

    [Fact]
    public void Select_UsesFastModelForSimpleRequestWhenInstalledAndMemoryIsAvailable()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: false,
            new[] { "qwen3:1.7b", "qwen3.5:4b" },
            8 * GiB);

        Assert.Equal("qwen3.5:4b", decision.Model);
        Assert.Equal("Fast", decision.Profile);
    }

    [Fact]
    public void Select_UsesDeepModelOnlyWhenInstalledAndMemoryThresholdIsMet()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: true,
            new[] { "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b" },
            12 * GiB);

        Assert.Equal("qwen3.5:9b", decision.Model);
        Assert.Equal("Deep", decision.Profile);
    }

    [Fact]
    public void Select_FallsBackToFastModelWhenDeepModelExceedsMemoryBudget()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: true,
            new[] { "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b" },
            8 * GiB);

        Assert.Equal("qwen3.5:4b", decision.Model);
        Assert.Equal("Fast", decision.Profile);
    }

    [Fact]
    public void Select_UsesConfiguredModelWhenAvailableMemoryIsTooLow()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: false,
            new[] { "qwen3:1.7b", "qwen3.5:4b" },
            5 * GiB);

        Assert.Equal("qwen3:1.7b", decision.Model);
        Assert.Equal("ConfiguredFallback", decision.Profile);
    }

    [Fact]
    public void Select_UsesConfiguredModelWhenCandidateIsNotInstalled()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: true,
            new[] { "qwen3:1.7b" },
            14 * GiB);

        Assert.Equal("qwen3:1.7b", decision.Model);
        Assert.Equal("ConfiguredFallback", decision.Profile);
    }

    [Fact]
    public void Select_DoesNotOverrideNonQwenConfiguredModel()
    {
        var decision = AsterModelSelectionService.Select(
            "llama3.2:3b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: true,
            new[] { "qwen3.5:4b", "qwen3.5:9b" },
            14 * GiB);

        Assert.Equal("llama3.2:3b", decision.Model);
        Assert.Equal("Configured", decision.Profile);
    }

    [Fact]
    public void Select_RespectsDisabledAutomaticRouting()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: true,
            new[] { "qwen3.5:4b", "qwen3.5:9b" },
            14 * GiB,
            automaticRoutingEnabled: false);

        Assert.Equal("qwen3:1.7b", decision.Model);
        Assert.Equal("Configured", decision.Profile);
    }

    [Fact]
    public void Select_MatchesInstalledModelNamesCaseInsensitively()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "QWEN3.5:4B", "QWEN3.5:9B",
            requiresDeepReasoning: false,
            new[] { "qwen3:1.7b", "qwen3.5:4b" },
            8 * GiB);

        Assert.Equal("QWEN3.5:4B", decision.Model);
        Assert.Equal("Fast", decision.Profile);
    }

    [Fact]
    public void Select_UsesInstalledCodingModelWhenCodingTaskAndMemoryAreAvailable()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: true,
            new[] { "qwen3:1.7b", "qwen3.5:4b", "qwen2.5-coder:3b" },
            8 * GiB,
            requiresCoding: true,
            codingModel: "qwen2.5-coder:3b");

        Assert.Equal("qwen2.5-coder:3b", decision.Model);
        Assert.Equal("Coding", decision.Profile);
    }

    [Fact]
    public void Select_FallsBackToFastModelWhenCodingModelIsNotInstalled()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: true,
            new[] { "qwen3:1.7b", "qwen3.5:4b" },
            8 * GiB,
            requiresCoding: true,
            codingModel: "qwen2.5-coder:3b");

        Assert.Equal("qwen3.5:4b", decision.Model);
        Assert.Equal("Fast", decision.Profile);
    }

    [Fact]
    public void Select_DoesNotChooseCodingModelWhenMemoryIsBelowSafetyThreshold()
    {
        var decision = AsterModelSelectionService.Select(
            "qwen3:1.7b", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: false,
            new[] { "qwen3:1.7b", "qwen2.5-coder:3b" },
            5 * GiB,
            requiresCoding: true,
            codingModel: "qwen2.5-coder:3b");

        Assert.Equal("qwen3:1.7b", decision.Model);
        Assert.Equal("ConfiguredFallback", decision.Profile);
    }

    [Fact]
    public void Select_RejectsMissingConfiguredFallback()
    {
        Assert.Throws<ArgumentException>(() => AsterModelSelectionService.Select(
            " ", "qwen3.5:4b", "qwen3.5:9b",
            requiresDeepReasoning: false,
            new[] { "qwen3.5:4b" },
            8 * GiB));
    }
}
