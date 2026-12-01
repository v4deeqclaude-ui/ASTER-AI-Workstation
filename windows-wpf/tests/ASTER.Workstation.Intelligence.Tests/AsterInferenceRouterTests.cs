using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterInferenceRouterTests
{
    [Theory]
    [InlineData("привет")]
    [InlineData("спасибо")]
    [InlineData("Как дела?")]
    public void Select_UsesFastModeForSimpleMessages(string message)
    {
        var decision = AsterInferenceRouter.Select("qwen3:1.7b", message);

        Assert.False(decision.Think);
        Assert.Equal("Fast", decision.Profile);
    }

    [Theory]
    [InlineData("Составь подробный план модернизации приложения по этапам.")]
    [InlineData("Проанализируй архитектуру и найди причину зависания.")]
    [InlineData("Исправь ошибку в коде C# и добавь тесты.")]
    public void Select_EnablesThinkingForComplexMessages(string message)
    {
        var decision = AsterInferenceRouter.Select("qwen3:1.7b", message);

        Assert.True(decision.Think);
        Assert.Equal("Deep", decision.Profile);
    }

    [Fact]
    public void Select_UsesPriorGoalForShortFollowUp()
    {
        var decision = AsterInferenceRouter.Select(
            "qwen3:1.7b",
            "продолжай",
            "Разработай подробную архитектуру и реализуй многоэтапную оптимизацию.");

        Assert.True(decision.Think);
    }

    [Fact]
    public void Select_DoesNotForceThinkingForOtherModelFamilies()
    {
        var decision = AsterInferenceRouter.Select("llama3.2:3b", "Проанализируй сложную архитектуру.");

        Assert.Null(decision.Think);
        Assert.Equal("ModelDefault", decision.Profile);
    }

    [Fact]
    public void Select_RespectsExplicitFastOverride()
    {
        var decision = AsterInferenceRouter.Select(
            "qwen3:1.7b",
            "Составь подробный план.",
            forceFast: true);

        Assert.False(decision.Think);
    }

    [Fact]
    public void Select_RespectsExplicitDeepOverride()
    {
        var decision = AsterInferenceRouter.Select(
            "qwen3:1.7b",
            "привет",
            forceDeepReasoning: true);

        Assert.True(decision.Think);
    }

    [Theory]
    [InlineData("Объясни, почему первый запрос медленнее повторного.")]
    [InlineData("Сравни два варианта и объясни разницу.")]
    public void Select_UsesBalancedModeForModerateAnalysis(string message)
    {
        var decision = AsterInferenceRouter.Select("qwen3:1.7b", message);

        Assert.True(decision.Think);
        Assert.Equal("Balanced", decision.Profile);
        Assert.Equal(512, decision.OutputTokenBudget);
    }

    [Fact]
    public void Select_UsesLargerOutputBudgetForDeepReasoning()
    {
        var decision = AsterInferenceRouter.Select(
            "qwen3:1.7b", "Исправь ошибку в коде C# и добавь автоматические тесты.");

        Assert.Equal("Deep", decision.Profile);
        Assert.Equal(1024, decision.OutputTokenBudget);
    }

    [Fact]
    public void IsCodingTask_DetectsSourceCodeIncludedInAttachmentContext()
    {
        const string attachmentContext = "Проверь приложенный файл:\npublic sealed class PlayerController { }";

        Assert.True(AsterInferenceRouter.IsCodingTask(attachmentContext));
    }

    [Fact]
    public void IsCodingTask_DoesNotClassifySimpleConversationAsCoding()
    {
        Assert.False(AsterInferenceRouter.IsCodingTask("Привет, как дела?"));
    }

    [Fact]
    public void Select_UsesSmallOutputBudgetForFastMode()
    {
        var decision = AsterInferenceRouter.Select("qwen3:1.7b", "Привет");

        Assert.Equal("Fast", decision.Profile);
        Assert.Equal(256, decision.OutputTokenBudget);
    }
}
