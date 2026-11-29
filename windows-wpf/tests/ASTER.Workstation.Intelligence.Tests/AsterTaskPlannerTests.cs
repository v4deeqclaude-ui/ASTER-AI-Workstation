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
    public void Planner_TreatsComparisonAsAnActionableRequest()
    {
        var guidance = AsterTaskPlanner.BuildGuidance(
            "CHAT",
            "Сравни локальную Qwen и облачную модель по скорости и качеству.");

        Assert.Contains("ПРАКТИЧЕСКОЕ ДЕЙСТВИЕ", guidance);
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
    public void MemoryRanking_PrioritizesRelatedMusicContext()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 1, Category = "Музыка", Fact = "Работаю с FL Studio и создаю MIDI-партии",
                SourceWorkspace = "MUSIC", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 2
            },
            new AsterMemoryEntry
            {
                Id = 2, Category = "Проекты", Fact = "Разрабатываю сцену Unity для игры",
                SourceWorkspace = "GAME", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 10
            }
        };

        var ranked = AsterMemoryService.RankMemories(memories, "FL Studio MIDI", 6, "MUSIC", now);

        Assert.Single(ranked);
        Assert.Equal(1, ranked[0].Id);
    }

    [Fact]
    public void MemoryRanking_DoesNotMatchOnlyPartialShortSubstrings()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 1, Category = "Технологии", Fact = "Кодировка интерфейса UTF-8",
                SourceWorkspace = "CHAT", Confidence = 0.9, CreatedUtc = now,
                UpdatedUtc = now
            }
        };

        var ranked = AsterMemoryService.RankMemories(memories, "код", 6, "CHAT", now);

        Assert.Empty(ranked);
    }

    [Fact]
    public void MemoryRanking_UsesRepeatedlyHelpfulMemoriesAsTieBreaker()
    {
        var now = DateTime.UtcNow;
        var memories = new[]
        {
            new AsterMemoryEntry
            {
                Id = 1, Category = "Проекты", Fact = "Мой проект ASTER",
                SourceWorkspace = "CHAT", Confidence = 0.8, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 20, LastUsedUtc = now
            },
            new AsterMemoryEntry
            {
                Id = 2, Category = "Проекты", Fact = "Мой проект ASTER",
                SourceWorkspace = "CHAT", Confidence = 0.8, CreatedUtc = now,
                UpdatedUtc = now, UseCount = 0
            }
        };

        var ranked = AsterMemoryService.RankMemories(memories, "проект ASTER", 6, "CHAT", now);

        Assert.Equal(new long[] { 1, 2 }, ranked.Select(x => x.Id));
    }

    [Fact]
    public void FollowUpWithoutPriorContext_RemainsDirect()
    {
        var guidance = AsterTaskPlanner.BuildGuidance("CHAT", "давай");

        Assert.Contains("ПРЯМОЙ ОТВЕТ", guidance);
        Assert.DoesNotContain("КОНТЕКСТ ПРОДОЛЖЕНИЯ", guidance);
    }
}
