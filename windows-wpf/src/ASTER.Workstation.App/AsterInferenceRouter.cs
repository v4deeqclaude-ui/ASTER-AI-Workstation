namespace ASTER.Workstation.App;

public sealed record AsterInferenceDecision(
    bool? Think,
    string Profile,
    string Reason,
    int OutputTokenBudget = 512);

/// <summary>
/// Selects a lightweight or reasoning-oriented Ollama request profile.
/// This is deterministic routing; it does not make additional model calls.
/// </summary>
public static class AsterInferenceRouter
{
    private static readonly string[] DeepReasoningMarkers =
    {
        "подробно", "глубоко", "проанализируй", "проанализировать",
        "обоснуй", "рассчитай", "поэтапно", "по шагам",
        "архитектура", "оптимизируй", "диагностируй", "найди причину",
        "исправь ошибку", "разработай", "реализуй", "проверь весь",
        "multi-step", "debug", "refactor", "architecture", "benchmark",
        "analyze", "analyse", "reason step by step"
    };

    private static readonly string[] CodeMarkers =
    {
        "код", "программ", "скрипт", "класс ", "метод ", "функци",
        "class ", "namespace ", "using system", "public sealed", "public static",
        "private ", "protected ", "void ", "return ", "async ", "await ",
        "def ", "import ", "c#", "powershell", "sql", "exception", "stack trace", "api"
    };

    public static bool IsCodingTask(string? message, string? priorUserMessage = null)
    {
        var current = (message ?? "").Trim();
        var effectiveText = !string.IsNullOrWhiteSpace(priorUserMessage)
            ? priorUserMessage + "\n" + current
            : current;
        var normalized = effectiveText.ToLowerInvariant();
        return CodeMarkers.Any(marker => normalized.Contains(marker, StringComparison.Ordinal));
    }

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
                "Для выбранной модели режим thinking не задаётся автоматически.",
                512);
        }

        if (forceFast)
            return new AsterInferenceDecision(false, "Fast", "Быстрый режим принудительно выбран вызывающим компонентом.", 256);

        if (forceDeepReasoning)
            return new AsterInferenceDecision(true, "Deep", "Глубокое рассуждение требуется для текущей операции.", 1024);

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
            intent.Kind is AsterIntentKind.Troubleshoot or AsterIntentKind.Plan or
                AsterIntentKind.Create or AsterIntentKind.Modify or AsterIntentKind.Execute ||
            effectiveText.Length >= 700 ||
            DeepReasoningMarkers.Any(marker => normalized.Contains(marker, StringComparison.Ordinal)) ||
            CodeMarkers.Any(marker => normalized.Contains(marker, StringComparison.Ordinal));

        if (requiresDeepReasoning)
            return new AsterInferenceDecision(true, "Deep",
                "Обнаружена многоэтапная, техническая или сложная аналитическая задача.", 1024);

        var requiresBalancedReasoning =
            intent.Kind is AsterIntentKind.Explain or AsterIntentKind.Compare ||
            effectiveText.Length >= 200 ||
            new[] { "почему", "объясни", "сравни", "сравнение", "разница", "обоснуй" }
                .Any(marker => normalized.Contains(marker, StringComparison.Ordinal));

        return requiresBalancedReasoning
            ? new AsterInferenceDecision(true, "Balanced",
                "Нужен расширенный ответ без максимального бюджета глубокого режима.", 512)
            : new AsterInferenceDecision(false, "Fast",
                "Простой запрос: используется быстрый профиль с небольшим бюджетом ответа.", 256);
    }
}
