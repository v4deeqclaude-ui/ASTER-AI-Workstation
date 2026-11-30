using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterReasoningEngineTests
{
    [Fact]
    public void Analyze_DetectsAmbiguousDestructiveActionAndRequiresClarification()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Удали старые записи.");

        Assert.Equal("HIGH", analysis.RiskLevel);
        Assert.True(analysis.RequiresApproval);
        Assert.True(analysis.RequiresClarification);
        Assert.Contains(analysis.MissingInformation, item => item.Contains("критери", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_DoesNotTreatHowToQuestionAsAnExecutionRequest()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Как удалить старые записи?");

        Assert.False(analysis.RequiresApproval);
        Assert.False(analysis.RequiresClarification);
        Assert.Equal("LOW", analysis.RiskLevel);
    }

    [Fact]
    public void Analyze_ExplanatoryRequestWithHowToInfinitiveRemainsInformational()
    {
        var analysis = AsterReasoningService.Analyze(
            "CHAT",
            "Объясни, как удалить старые записи?");

        Assert.False(analysis.RequiresApproval);
        Assert.False(analysis.RequiresClarification);
        Assert.Equal("LOW", analysis.RiskLevel);
    }

    [Theory]
    [InlineData("Объясни, как удалить старые записи, а затем удали файл old.tmp.")]
    [InlineData("Расскажи, как опубликовать отчёт, а затем опубликуй его в GitHub.")]
    public void Analyze_ExplanatoryOpeningDoesNotHideExplicitActionCommand(string request)
    {
        var analysis = AsterReasoningService.Analyze("CHAT", request);

        Assert.True(analysis.RequiresApproval);
        Assert.Equal("HIGH", analysis.RiskLevel);
    }

    [Fact]
    public void Analyze_AllowsExplicitTargetButStillRequiresApproval()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Удали файл Assets/old.tmp.");

        Assert.Equal("HIGH", analysis.RiskLevel);
        Assert.True(analysis.RequiresApproval);
        Assert.False(analysis.RequiresClarification);
    }

    [Fact]
    public void Analyze_DetectsContradictoryInstructions()
    {
        var analysis = AsterReasoningService.Analyze(
            "CHAT",
            "Не публикуй отчёт. Опубликуй отчёт в GitHub.");

        Assert.True(analysis.RequiresClarification);
        Assert.Contains(analysis.Conflicts, item => item.Contains("противоречие", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_DoesNotTreatExplicitProhibitionAsApproval()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Не удаляй старые записи.");

        Assert.False(analysis.RequiresApproval);
        Assert.NotEqual("HIGH", analysis.RiskLevel);
    }

    [Fact]
    public void Analyze_DetectsMissingPublicationDestination()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Опубликуй отчёт.");

        Assert.True(analysis.RequiresApproval);
        Assert.True(analysis.RequiresClarification);
        Assert.Contains(analysis.MissingInformation, item => item.Contains("опубликовать материал", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_DetectsMissingRecipientForExternalSend()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Отправь готовый отчёт.");

        Assert.True(analysis.RequiresApproval);
        Assert.True(analysis.RequiresClarification);
        Assert.Contains(analysis.MissingInformation, item => item.Contains("какой канал отправить", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_RequiresBudgetForFinancialAction()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Оплати заказ.");

        Assert.True(analysis.RequiresApproval);
        Assert.True(analysis.RequiresClarification);
        Assert.Contains(analysis.MissingInformation, item => item.Contains("бюджет", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_AcceptsExplicitRecipientAndBudgetWithoutClarification()
    {
        var send = AsterReasoningService.Analyze("CHAT", "Отправь готовый отчёт мне.");
        var payment = AsterReasoningService.Analyze("CHAT", "Оплати заказ на 50 евро.");

        Assert.True(send.RequiresApproval);
        Assert.False(send.RequiresClarification);
        Assert.True(payment.RequiresApproval);
        Assert.False(payment.RequiresClarification);
    }

    [Fact]
    public void Analyze_RequiresEnvironmentForDeployment()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Разверни приложение.");

        Assert.True(analysis.RequiresApproval);
        Assert.True(analysis.RequiresClarification);
        Assert.Contains(analysis.MissingInformation, item => item.Contains("какую среду", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_RecognizesDependenciesAndBuildsVerificationChecklist()
    {
        var analysis = AsterReasoningService.Analyze(
            "CHAT",
            "Сначала проверь проект, затем исправь ошибки и собери приложение. Не меняй основную ветку.");

        Assert.True(analysis.RequiresPlan);
        Assert.True(analysis.RequiresVerification);
        Assert.Single(analysis.Dependencies);
        Assert.Contains(analysis.VerificationChecklist, item => item.Contains("ограничением", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(analysis.VerificationChecklist, item => item.Contains("наблюдаемый результат", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_RequiresTargetBranchForMerge()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Объедини изменения.");

        Assert.True(analysis.RequiresApproval);
        Assert.True(analysis.RequiresClarification);
        Assert.Contains(analysis.MissingInformation, item => item.Contains("целевую ветку", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildGuidance_StopsToolsWhenClarificationIsRequired()
    {
        var guidance = AsterReasoningService.BuildGuidance("CHAT", "Удали старые записи.");

        Assert.Contains("УРОВЕНЬ РИСКА: HIGH", guidance);
        Assert.Contains("ОСТАНОВИ ВЫПОЛНЕНИЕ", guidance);
        Assert.Contains("неоднозначного действия", guidance);
    }

    [Fact]
    public void BuildClarificationResponse_ContainsOnlyConcreteQuestions()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "Опубликуй отчёт.");
        var response = AsterReasoningService.BuildClarificationResponse(analysis);

        Assert.Contains("Перед выполнением нужно уточнить", response);
        Assert.Contains("Где именно опубликовать", response);
    }
}
