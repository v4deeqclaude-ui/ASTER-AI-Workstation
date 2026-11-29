using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterTaskPlannerTests
{
    [Fact]
    public void ShortContinueMessage_InheritsPreviousMultiStepTask()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "давай",
            "Создай проект, затем подключи интеграцию и проверь результат по шагам.");

        Assert.Contains("МНОГОЭТАПНАЯ ЗАДАЧА", guidance);
        Assert.Contains("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }

    [Fact]
    public void ShortContinueMessage_InheritsPreviousAction()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "продолжай",
            "Добавь новый инструмент в музыкальный проект.");

        Assert.Contains("ПРАКТИЧЕСКОЕ ДЕЙСТВИЕ", guidance);
        Assert.Contains("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }

    [Fact]
    public void SimpleQuestion_DoesNotBecomeAction()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "Почему небо голубое?");

        Assert.Contains("ПРЯМОЙ ОТВЕТ", guidance);
        Assert.DoesNotContain("ПРАКТИЧЕСКОЕ ДЕЙСТВИЕ", guidance);
    }

    [Fact]
    public void ExplicitMultiStepRequest_IsPlanned()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "Сначала проверь проект, затем исправь ошибки и после этого собери приложение.");

        Assert.Contains("МНОГОЭТАПНАЯ ЗАДАЧА", guidance);
    }

    [Fact]
    public void IntentAnalyzer_DetectsTroubleshootingAndComparison()
    {
        Assert.Equal(AsterIntentKind.Troubleshoot, AsterIntentAnalyzer.Analyze("FL Studio не отвечает, помоги найти ошибку").Kind);
        Assert.Equal(AsterIntentKind.Compare, AsterIntentAnalyzer.Analyze("Сравни два варианта и скажи, что лучше").Kind);
    }

    [Fact]
    public void IntentAnalyzer_PreservesPriorIntentForShortFollowUp()
    {
        var result = AsterIntentAnalyzer.Analyze("давай", "Исправь ошибку запуска приложения.");
        Assert.Equal(AsterIntentKind.Troubleshoot, result.Kind);
        Assert.True(result.IsFollowUp);
    }

    [Fact]
    public void IntentAnalyzer_DoesNotTreatLongMessageAsFollowUp()
    {
        Assert.False(AsterIntentAnalyzer.IsShortFollowUp("давай создадим совершенно новый проект"));
    }

    [Fact]
    public void MemoryCapture_StoresExplicitPreference()
    {
        var accepted = AsterMemoryService.TryBuildMemoryCandidate(
            "Я предпочитаю работать с локальной моделью без облачных сервисов.",
            out var category, out var fact, out var confidence);

        Assert.True(accepted);
        Assert.Equal("Предпочтения", category);
        Assert.Contains("локальной моделью", fact);
        Assert.Equal(0.82, confidence);
    }

    [Fact]
    public void MemoryCapture_RejectsSensitiveAndQuestionMessages()
    {
        Assert.False(AsterMemoryService.TryBuildMemoryCandidate(
            "Запомни мой пароль от аккаунта: example123", out _, out _, out _));
        Assert.False(AsterMemoryService.TryBuildMemoryCandidate(
            "Я предпочитаю локальную модель?", out _, out _, out _));
    }

    [Fact]
    public void MemoryCapture_RecognizesCurrentProjectContext()
    {
        var accepted = AsterMemoryService.TryBuildMemoryCandidate(
            "Сейчас работаю над проектом ASTER AI Workstation.",
            out var category, out _, out _);

        Assert.True(accepted);
        Assert.Equal("Проекты", category);
    }

    [Fact]
    public void FollowUpWithoutPriorContext_RemainsDirect()
    {
        var guidance = AsterTaskPlanner.BuildGuidance("CHAT", "давай");

        Assert.Contains("ПРЯМОЙ ОТВЕТ", guidance);
        Assert.DoesNotContain("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }
}
