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
        var isShortFollowUp = AsterIntentAnalyzer.IsContextualFollowUp(message, priorUserMessage);
        var planningMessage = isShortFollowUp
            ? priorUserMessage!.Trim() + "\nУточнение пользователя: " + message
            : message;
        if (message.Length == 0) return "ЗАПРОС: пользователь пока не предоставил текстовую задачу.";

        var intent = AsterIntentAnalyzer.Analyze(message, priorUserMessage);
        var words = Regex.Matches(planningMessage, @"[\p{L}\p{N}]{3,}").Count;
        var hasAction = intent.Kind is AsterIntentKind.Troubleshoot or AsterIntentKind.Create or
            AsterIntentKind.Modify or AsterIntentKind.Execute or AsterIntentKind.Compare or AsterIntentKind.Plan ||
            ActionWords.Any(x => planningMessage.Contains(x, StringComparison.OrdinalIgnoreCase));
        var hasSequence = intent.IsMultiStep ||
            MultiStepWords.Any(x => planningMessage.Contains(x, StringComparison.OrdinalIgnoreCase));
        var hasSeveralRequests = Regex.IsMatch(planningMessage, @"(?:\n\s*[-*•]\s|\n\s*\d+[.)]\s)|(?:;\s*и\s)|(?:,\s*а\s)");

        var complexity = (hasSequence || hasSeveralRequests || (hasAction && words >= 18))
            ? "MULTI_STEP"
            : (hasAction ? "ACTION" : "DIRECT");

        var guidance = complexity switch
        {
            "MULTI_STEP" => """
                ФОРМАТ РАБОТЫ: МНОГОЭТАПНАЯ ЗАДАЧА.
                1. Разбей запрос на 2–5 конкретных этапов в правильном порядке.
                2. Для каждого нумерованного этапа явно укажи зависимость в конце строки:
                   [зависит от: нет] — если этап независим;
                   [зависит от: 1, 2] — если нужны указанные предварительные этапы.
                   Не считай соседство в списке доказательством зависимости; если зависимость неясна, укажи предыдущий обязательный этап.
                3. Выполни только этапы, чьи зависимости уже подтверждены. Независимые готовые этапы можно выполнять отдельно.
                4. После каждого действия проверь его фактический результат, если инструмент позволяет это сделать.
                5. Ответ инструмента не равен доказательству успеха. Не объявляй этап завершённым без проверки или явного подтверждения пользователя.
                6. Не повторяй автоматически операции записи, удаления, отправки, публикации, установки и другие действия с побочными эффектами.
                7. В конце укажи: готово, проверено, заблокировано, осталось. Не останавливайся на одном плане, если можешь безопасно продолжить выполнение.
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
