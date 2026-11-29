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
    public void FollowUpWithoutPriorContext_RemainsDirect()
    {
        var guidance = AsterTaskPlanner.BuildGuidance("CHAT", "давай");

        Assert.Contains("ПРЯМОЙ ОТВЕТ", guidance);
        Assert.DoesNotContain("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }
}
