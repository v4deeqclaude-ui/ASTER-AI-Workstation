using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

public sealed record AsterReasoningAnalysis(
    string Goal,
    IReadOnlyList<string> Constraints,
    bool RequiresPlan,
    bool RequiresVerification,
    bool RequiresApproval,
    bool IsFollowUp);

/// <summary>
/// Builds a compact task contract for the local model: goal, explicit constraints,
/// dependencies, verification, and approval boundaries.
/// </summary>
public static class AsterReasoningService
{
    private static readonly string[] ConstraintMarkers =
    {
        "не ", "без ", "только ", "сохрани", "обязательно", "нельзя",
        "не удаляй", "не меняй", "не изменяй", "не объединяй",
        "не устанавливай", "не скачивай", "не публикуй"
    };

    private static readonly string[] ApprovalMarkers =
    {
        "удали", "удалить", "очисти", "очистить", "сбрось", "сбросить",
        "перезапиши", "перезаписать", "замени", "заменить", "опубликуй",
        "опубликовать", "отправь", "отправить", "оплати", "оплатить",
        "купи", "купить", "слий", "слить", "merge", "deploy", "drop table"
    };

    public static AsterReasoningAnalysis Analyze(
        string workspaceKey,
        string userMessage,
        string? priorUserMessage = null)
    {
        var current = (userMessage ?? "").Trim();
        var isFollowUp = AsterIntentAnalyzer.IsShortFollowUp(current) &&
            !string.IsNullOrWhiteSpace(priorUserMessage);
        var goal = isFollowUp ? priorUserMessage!.Trim() : current;
        var intent = AsterIntentAnalyzer.Analyze(current, priorUserMessage);
        var constraints = ExtractConstraints(goal);
        var taskGuidance = AsterTaskPlanner.BuildGuidance(workspaceKey, current, priorUserMessage);
        var requiresPlan = intent.IsMultiStep ||
            taskGuidance.Contains("МНОГОЭТАПНАЯ ЗАДАЧА", StringComparison.Ordinal);
        var requiresVerification = intent.Kind is AsterIntentKind.Create or AsterIntentKind.Modify or
            AsterIntentKind.Execute or AsterIntentKind.Troubleshoot or AsterIntentKind.Compare or AsterIntentKind.Plan;
        var requiresApproval = ApprovalMarkers.Any(marker =>
            goal.Contains(marker, StringComparison.OrdinalIgnoreCase));

        return new AsterReasoningAnalysis(
            goal,
            constraints,
            requiresPlan,
            requiresVerification,
            requiresApproval,
            isFollowUp);
    }

    public static string BuildGuidance(
        string workspaceKey,
        string userMessage,
        string? priorUserMessage = null)
    {
        var analysis = Analyze(workspaceKey, userMessage, priorUserMessage);
        if (!analysis.RequiresPlan && !analysis.RequiresVerification &&
            !analysis.RequiresApproval && analysis.Constraints.Count == 0)
            return "РАССУЖДЕНИЕ: ответь прямо; не усложняй простую задачу и не придумывай отсутствующие требования.";

        var prompt = new System.Text.StringBuilder();
        prompt.AppendLine("КОНТРАКТ РЕШЕНИЯ ЗАДАЧИ:");
        if (analysis.IsFollowUp)
            prompt.AppendLine("Текущая короткая реплика продолжает предыдущую цель; не теряй её требования.");
        if (analysis.Constraints.Count > 0)
        {
            prompt.AppendLine("ЯВНЫЕ ОГРАНИЧЕНИЯ ПОЛЬЗОВАТЕЛЯ (соблюдай их):");
            foreach (var constraint in analysis.Constraints)
                prompt.Append("• ").AppendLine(constraint);
        }
        if (analysis.RequiresPlan)
            prompt.AppendLine("ПЛАН: разбей цель на этапы, обозначь зависимости, критерий готовности и безопасный следующий шаг.");
        if (analysis.RequiresVerification)
            prompt.AppendLine("ПРОВЕРКА: для каждого действия определи наблюдаемый результат и проверь его доступным способом; не подменяй факт предположением.");
        if (analysis.RequiresApproval)
            prompt.AppendLine("ГРАНИЦА БЕЗОПАСНОСТИ: обнаружено потенциально необратимое или внешнее действие. Не выполняй его без необходимого явного подтверждения пользователя.");
        prompt.AppendLine("РАССУЖДЕНИЕ: отделяй подтверждённые факты от предположений; если есть блокировка, продолжай независимые безопасные части задачи.");
        prompt.AppendLine("В ответе показывай краткий план и выводы, но не раскрывай внутреннюю цепочку рассуждений.");
        return prompt.ToString().Trim();
    }

    private static IReadOnlyList<string> ExtractConstraints(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal))
            return Array.Empty<string>();

        return Regex.Split(goal, @"(?<=[.!?;])\s+|\r?\n")
            .Select(part => Regex.Replace(part.Trim(), @"^\s*(?:[-*•]|\d+[.)])\s*", "").Trim())
            .Where(part => part.Length is >= 4 and <= 220 &&
                (ConstraintMarkers.Any(marker => part.StartsWith(marker, StringComparison.OrdinalIgnoreCase)) ||
                 Regex.IsMatch(part, @"\b(не|без|только|сохрани|обязательно|нельзя)\b", RegexOptions.IgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();
    }
}
