using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

public sealed record AsterConversationContext(
    bool IsFollowUp,
    bool IsNegativeReply,
    string? PriorUserMessage,
    string? PriorAssistantContext,
    string MemoryQuery);

/// <summary>
/// Resolves short replies against the immediately preceding assistant turn and
/// builds a bounded, workspace-local conversation context without model calls.
/// </summary>
public static class AsterConversationContextService
{
    private const int MaxHistoryMessages = 16;
    private const int MaxPriorUserCharacters = 2_000;
    private const int MaxAssistantContextCharacters = 1_200;

    public static AsterConversationContext Analyze(
        IReadOnlyList<(string Role, string Content)> history,
        string currentMessage)
    {
        var current = (currentMessage ?? "").Trim();
        if (current.Length == 0)
            return new AsterConversationContext(false, false, null, null, "");

        var messages = history ?? Array.Empty<(string Role, string Content)>();
        var currentIndex = -1;
        for (var index = messages.Count - 1; index >= 0; index--)
        {
            if (string.Equals(messages[index].Role, "user", StringComparison.OrdinalIgnoreCase))
            {
                currentIndex = index;
                break;
            }
        }

        if (currentIndex < 0)
            return new AsterConversationContext(false, false, null, null, current);

        var assistantIndex = -1;
        for (var index = currentIndex - 1; index >= 0; index--)
        {
            if (string.Equals(messages[index].Role, "assistant", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(messages[index].Content))
            {
                assistantIndex = index;
                break;
            }
        }

        if (assistantIndex < 0)
            return new AsterConversationContext(false, false, null, null, current);

        var priorUser = "";
        for (var index = assistantIndex - 1; index >= 0; index--)
        {
            if (string.Equals(messages[index].Role, "user", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(messages[index].Content))
            {
                priorUser = messages[index].Content.Trim();
                break;
            }
        }

        var assistantMessage = messages[assistantIndex].Content.Trim();
        var isFollowUp = priorUser.Length > 0 &&
            (AsterIntentAnalyzer.IsShortFollowUp(current) || AsterIntentAnalyzer.IsCompactReply(current)) &&
            IsAssistantInvitation(assistantMessage);

        var isNegativeReply = isFollowUp && IsNegativeReplyText(current);
        var effectivePrior = isFollowUp ? Limit(priorUser, MaxPriorUserCharacters) : null;
        var assistantContext = isFollowUp
            ? Limit(assistantMessage, MaxAssistantContextCharacters)
            : null;

        var memoryQuery = isFollowUp
            ? "Текущий ответ пользователя: " + current + "\nКонтекст незавершённой просьбы: " + effectivePrior
            : current;

        return new AsterConversationContext(isFollowUp, isNegativeReply, effectivePrior, assistantContext, memoryQuery);
    }

    public static List<(string Role, string Content)> SelectRecentHistory(
        IReadOnlyList<(string Role, string Content)> history,
        int maxMessages = MaxHistoryMessages)
    {
        if (history is null || history.Count == 0 || maxMessages <= 0)
            return new();

        var selected = history.TakeLast(maxMessages).ToList();
        var currentUserIndex = selected.FindLastIndex(item =>
            string.Equals(item.Role, "user", StringComparison.OrdinalIgnoreCase));

        for (var index = 0; index < selected.Count; index++)
        {
            var item = selected[index];
            if (index == currentUserIndex) continue;

            var limit = string.Equals(item.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? 1_400
                : 2_200;
            selected[index] = (item.Role, LimitWithEdges(item.Content, limit));
        }

        return selected;
    }

    private static bool IsNegativeReplyText(string message)
    {
        var normalized = Regex.Replace(message.ToLowerInvariant(), @"[^\p{L}\p{N}\s]", " ");
        normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
        return normalized == "нет" ||
            normalized.StartsWith("нет ", StringComparison.Ordinal) ||
            normalized == "не надо" ||
            normalized.StartsWith("не надо ", StringComparison.Ordinal) ||
            normalized == "не хочу" ||
            normalized.StartsWith("не хочу ", StringComparison.Ordinal) ||
            normalized == "не подходит" ||
            normalized == "не то";
    }

    private static bool IsAssistantInvitation(string message)
    {
        var tail = message.Length > 900 ? message[^900..] : message;
        if (tail.Contains('?') || tail.Contains('？')) return true;

        var invitations = new[]
        {
            "если хочешь", "если нужно", "могу продолжить", "могу сделать",
            "готов продолжить", "хочешь, чтобы", "хочешь чтобы", "продолжить работу",
            "следующий шаг", "следующим шагом", "следующим этапом", "дальше могу",
            "напиши, если", "скажи, если", "выбери вариант", "какой вариант",
            "какой из вариантов", "нужно ли продолжать"
        };

        return invitations.Any(marker => tail.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static string Limit(string value, int maxLength)
    {
        var normalized = (value ?? "").Trim();
        return normalized.Length <= maxLength
            ? normalized
            : normalized[..maxLength] + "\n[Контекст сокращён]";
    }

    private static string LimitWithEdges(string value, int maxLength)
    {
        var text = (value ?? "").Trim();
        if (text.Length <= maxLength) return text;

        const string marker = "\n[…середина длинного сообщения опущена…]\n";
        var availableCharacters = Math.Max(0, maxLength - marker.Length);
        var headLength = (availableCharacters * 3) / 4;
        var tailLength = availableCharacters - headLength;
        return text[..headLength] + marker + (tailLength == 0 ? "" : text[^tailLength..]);
    }
}
