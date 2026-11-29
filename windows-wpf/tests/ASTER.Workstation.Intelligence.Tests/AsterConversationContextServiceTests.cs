using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterConversationContextServiceTests
{
    [Fact]
    public void Analyze_ResolvesYesToAnExplicitAssistantInvitation()
    {
        var request = "Создай подробную MIDI-аранжировку для моего трека в FL Studio.";
        var history = new List<(string Role, string Content)>
        {
            ("user", request),
            ("assistant", "Я подготовила основу. Хочешь, чтобы я продолжила и добавила переходы?"),
            ("user", "давай")
        };

        var context = AsterConversationContextService.Analyze(history, "давай");

        Assert.True(context.IsFollowUp);
        Assert.False(context.IsNegativeReply);
        Assert.Equal(request, context.PriorUserMessage);
        Assert.NotNull(context.PriorAssistantContext);
        Assert.Contains("Хочешь", context.PriorAssistantContext!);
        Assert.Contains(request, context.MemoryQuery);
    }

    [Fact]
    public void Analyze_ResolvesPunctuatedChoiceAsFollowUp()
    {
        var history = new List<(string Role, string Content)>
        {
            ("user", "Сравни три варианта оформления."),
            ("assistant", "Какой вариант выбрать?"),
            ("user", "второй!")
        };

        var context = AsterConversationContextService.Analyze(history, "второй!");

        Assert.True(AsterIntentAnalyzer.IsShortFollowUp("второй!"));
        Assert.True(context.IsFollowUp);
        Assert.Equal("Сравни три варианта оформления.", context.PriorUserMessage);
    }

    [Fact]
    public void Analyze_ResolvesDetailedAnswerToClarificationAndKeepsOriginalGoal()
    {
        const string goal = "Удали старые записи из локальной базы.";
        var history = new List<(string Role, string Content)>
        {
            ("user", goal),
            ("assistant", "По какому критерию определить старые записи?"),
            ("user", "все записи старше года")
        };

        var context = AsterConversationContextService.Analyze(history, "все записи старше года");
        var reasoning = AsterReasoningService.Analyze("CHAT", "все записи старше года", context.PriorUserMessage);

        Assert.True(context.IsFollowUp);
        Assert.False(context.IsNegativeReply);
        Assert.Equal(goal, context.PriorUserMessage);
        Assert.True(reasoning.IsFollowUp);
        Assert.True(reasoning.RequiresApproval);
        Assert.False(reasoning.RequiresClarification);
        Assert.Contains("старше года", reasoning.ResolvedGoal);
        Assert.Contains("КОНТЕКСТ ПРОДОЛЖЕНИЯ",
            AsterTaskPlanner.BuildGuidance("CHAT", "все записи старше года", context.PriorUserMessage));
    }

    [Fact]
    public void Analyze_DoesNotTreatNegativeClarificationAsRefusal()
    {
        var history = new List<(string Role, string Content)>
        {
            ("user", "Удали старые записи."),
            ("assistant", "По какому критерию определить старые записи?"),
            ("user", "нет, все записи старше года")
        };

        var context = AsterConversationContextService.Analyze(history, "нет, все записи старше года");

        Assert.True(context.IsFollowUp);
        Assert.False(context.IsNegativeReply);
    }

    [Fact]
    public void Analyze_PreservesNegativeReplyToAssistantQuestion()
    {
        var history = new List<(string Role, string Content)>
        {
            ("user", "Предложи дополнительное изменение."),
            ("assistant", "Продолжить и внести это изменение?"),
            ("user", "нет, не нужно")
        };

        var context = AsterConversationContextService.Analyze(history, "нет, не нужно");

        Assert.True(context.IsFollowUp);
        Assert.True(context.IsNegativeReply);
        Assert.Equal("Предложи дополнительное изменение.", context.PriorUserMessage);
    }

    [Fact]
    public void NegativeFollowUp_DoesNotCreateAnExecutionTask()
    {
        var analysis = AsterReasoningService.Analyze("CHAT", "нет, не нужно");

        Assert.False(analysis.RequiresPlan);
        Assert.False(analysis.RequiresVerification);
        Assert.False(analysis.RequiresApproval);
    }

    [Fact]
    public void Analyze_DoesNotReuseCompletedRequestWithoutAnInvitation()
    {
        var history = new List<(string Role, string Content)>
        {
            ("user", "Объясни, как работает локальная память."),
            ("assistant", "Локальная память сохраняет важные факты на компьютере. На этом объяснение завершено."),
            ("user", "да")
        };

        var context = AsterConversationContextService.Analyze(history, "да");

        Assert.False(context.IsFollowUp);
        Assert.Null(context.PriorUserMessage);
        Assert.Equal("да", context.MemoryQuery);
    }

    [Fact]
    public void Analyze_DoesNotInventPriorContextWhenThereWasNoAssistantTurn()
    {
        var history = new List<(string Role, string Content)>
        {
            ("user", "Создай новый проект."),
            ("user", "давай")
        };

        var context = AsterConversationContextService.Analyze(history, "давай");

        Assert.False(context.IsFollowUp);
        Assert.Null(context.PriorUserMessage);
    }

    [Fact]
    public void SelectRecentHistory_KeepsCurrentMessageAndBoundsOlderTurns()
    {
        var history = Enumerable.Range(0, 22)
            .Select(index => (
                Role: index % 2 == 0 ? "user" : "assistant",
                Content: new string((char)('a' + index % 20), 3_000)))
            .ToList();
        history.Add(("user", "Текущий запрос без сокращения"));

        var selected = AsterConversationContextService.SelectRecentHistory(history, maxMessages: 8);

        Assert.Equal(8, selected.Count);
        Assert.Equal("Текущий запрос без сокращения", selected[^1].Content);
        Assert.All(selected.Take(7), item =>
        {
            var limit = item.Role == "assistant" ? 1_400 : 2_200;
            Assert.True(item.Content.Length <= limit);
        });
    }

    [Theory]
    [InlineData("да!", true)]
    [InlineData("нет, не нужно", true)]
    [InlineData("второй вариант", true)]
    [InlineData("почему это происходит подробно", false)]
    public void IsShortFollowUp_RecognizesCompactReplies(string message, bool expected)
    {
        Assert.Equal(expected, AsterIntentAnalyzer.IsShortFollowUp(message));
    }
}
