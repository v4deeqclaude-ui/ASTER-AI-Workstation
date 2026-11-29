using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

/// <summary>
/// Lightweight task-shaping for small local models. It classifies the request
/// and gives Qwen a short execution contract without pretending to execute tools.
/// </summary>
public static class AsterTaskPlanner
{
    private static readonly string[] ActionWords =
    {
        "создай", "сделай", "измени", "исправь", "установи", "добавь", "удали",
        "запусти", "подключи", "настрой", "собери", "проверь", "реализуй",
        "напиши", "подготовь", "сравни", "перенеси", "интегрируй", "автоматизируй"
    };

    private static readonly string[] MultiStepWords =
    {
        "по шагам", "по очереди", "сначала", "затем", "после этого", "весь проект",
        "полностью", "под ключ", "несколько", "все пункты", "этап", "интеграци"
    };

    public static string BuildGuidance(string workspaceKey, string userMessage, string? priorUserMessage = null)
    {
        var message = (userMessage ?? "").Trim();
        var wordCount = Regex.Matches(message, @"[\p{L}\p{N}]{2,}").Count;
        var isShortFollowUp = wordCount <= 4 &&
            new[] { "да", "давай", "продолжай", "продолжим", "сделай", "делай", "так", "верно", "хорошо", "ок", "ещё", "дальше" }
                .Any(marker => message.Equals(marker, StringComparison.OrdinalIgnoreCase) ||
                    message.StartsWith(marker + " ", StringComparison.OrdinalIgnoreCase));
        var planningMessage = isShortFollowUp && !string.IsNullOrWhiteSpace(priorUserMessage)
            ? priorUserMessage.Trim()
            : message;
        if (message.Length == 0) return "ЗАПРОС: пользователь пока не предоставил текстовую задачу.";

        var words = Regex.Matches(planningMessage, @"[\p{L}\p{N}]{3,}").Count;
        var hasAction = ActionWords.Any(x => planningMessage.Contains(x, StringComparison.OrdinalIgnoreCase));
        var hasSequence = MultiStepWords.Any(x => planningMessage.Contains(x, StringComparison.OrdinalIgnoreCase));
        var hasSeveralRequests = Regex.IsMatch(planningMessage, @"(?:\n\s*[-*•]\s|\n\s*\d+[.)]\s)|(?:;\s*и\s)|(?:,\s*а\s)");

        var complexity = (hasSequence || hasSeveralRequests || (hasAction && words >= 18))
            ? "MULTI_STEP"
            : (hasAction ? "ACTION" : "DIRECT");

        var guidance = complexity switch
        {
            "MULTI_STEP" => """
                ФОРМАТ РАБОТЫ: МНОГОЭТАПНАЯ ЗАДАЧА.
                1. Разбей запрос на 2–5 конкретных этапов в правильном порядке.
                2. Отметь зависимости и то, что можно делать независимо.
                3. Выполни доступные сейчас действия, используя только реально доступные инструменты.
                4. После каждого действия проверь его результат, если инструмент позволяет это сделать.
                5. Не объявляй этап завершённым без подтверждения. В конце укажи: готово, проверено, осталось.
                6. Не останавливайся на одном плане, если можешь безопасно продолжить выполнение.
                """,
            "ACTION" => """
                ФОРМАТ РАБОТЫ: ПРАКТИЧЕСКОЕ ДЕЙСТВИЕ.
                Уточни ожидаемый результат про себя, выполни доступное действие или подготовь точные шаги.
                После действия проверь результат. Не утверждай, что изменил приложение или файл, если инструмент этого не подтвердил.
                """,
            _ => """
                ФОРМАТ РАБОТЫ: ПРЯМОЙ ОТВЕТ.
                Отвечай по существу. Учитывай контекст, не усложняй простую задачу и не создавай ненужный план.
                """
        };

        return isShortFollowUp && !string.IsNullOrWhiteSpace(priorUserMessage)
            ? "КОНТЕКСТ ПРОДОЛЖЕНИЯ: текущее короткое сообщение относится к предыдущей задаче.\n" + guidance
            : guidance;
    }
}
