namespace ASTER.Workstation.App;

public sealed record AsterInferenceDecision(
    bool? Think,
    string Profile,
    string Reason);

/// <summary>
/// Selects a lightweight or reasoning-oriented Ollama request profile.
/// This is deterministic routing; it does not make additional model calls.
/// </summary>
public static class AsterInferenceRouter
{
    private static readonly string[] DeepReasoningMarkers =
    {
        "подробно", "глубоко", "проанализируй", "проанализировать",
        "обоснуй", "рассчитай", "сравни", "поэтапно", "по шагам",
        "архитектура", "оптимизируй", "диагностируй", "найди причину",
        "исправь ошибку", "разработай", "реализуй", "проверь весь",
        "multi-step", "debug", "refactor", "architecture", "benchmark",
        "analyze", "analyse", "reason step by step"
    };

    private static readonly string[] CodeMarkers =
    {
        "код", "программ", "скрипт", "класс ", "метод ", "функци",
        "c#", "powershell", "sql", "exception", "stack trace", "api"
    };

    public static AsterInferenceDecision Select(
        string? model,
        string? message,
        string? priorUserMessage = null,
        bool forceDeepReasoning = false,
        bool forceFast = false)
    {
        var modelName = (model ?? "").Trim();
        if (!modelName.StartsWith("qwen3", StringComparison.OrdinalIgnoreCase))
        {
            return new AsterInferenceDecision(
                null,
                "ModelDefault",
                "Для выбранной модели режим thinking не задаётся автоматически.");
        }

        if (forceFast)
            return new AsterInferenceDecision(false, "Fast", "Быстрый режим принудительно выбран вызывающим компонентом.");

        if (forceDeepReasoning)
            return new AsterInferenceDecision(true, "Deep", "Глубокое рассуждение требуется для текущей операции.");

        var current = (message ?? "").Trim();
        if (current.Length == 0)
            return new AsterInferenceDecision(false, "Fast", "Пустой или служебный запрос не требует глубокого рассуждения.");

        var intent = AsterIntentAnalyzer.Analyze(current, priorUserMessage);
        var effectiveText = intent.IsFollowUp && !string.IsNullOrWhiteSpace(priorUserMessage)
            ? priorUserMessage + "\n" + current
            : current;
        var normalized = effectiveText.ToLowerInvariant();

        var requiresDeepReasoning =
            intent.IsMultiStep ||
            intent.Kind is AsterIntentKind.Troubleshoot or AsterIntentKind.Compare or
                AsterIntentKind.Plan or AsterIntentKind.Create or AsterIntentKind.Modify or
                AsterIntentKind.Execute ||
            effectiveText.Length >= 700 ||
            DeepReasoningMarkers.Any(marker => normalized.Contains(marker, StringComparison.Ordinal)) ||
            CodeMarkers.Any(marker => normalized.Contains(marker, StringComparison.Ordinal));

        return requiresDeepReasoning
            ? new AsterInferenceDecision(true, "Deep", "Обнаружена многоэтапная, техническая или аналитическая задача.")
            : new AsterInferenceDecision(false, "Fast", "Простой или обычный запрос: глубокое рассуждение отключено для экономии времени.");
    }
}
