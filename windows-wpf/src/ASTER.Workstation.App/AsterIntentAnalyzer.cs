using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

public enum AsterIntentKind
{
    DirectAnswer,
    Explain,
    Create,
    Modify,
    Execute,
    Troubleshoot,
    Compare,
    Plan,
    Continue
}

public sealed record AsterIntentAnalysis(
    AsterIntentKind Kind,
    bool IsFollowUp,
    bool IsMultiStep,
    string Guidance);

/// <summary>
/// Lightweight intent interpretation designed for small local models.
/// It supplies a compact semantic hint; it does not replace the model or execute actions.
/// </summary>
public static class AsterIntentAnalyzer
{
    private static readonly string[] FollowUpMarkers =
    {
        "да", "давай", "продолжай", "продолжим", "сделай", "делай",
        "так", "верно", "хорошо", "ок", "окей", "ещё", "дальше", "готово",
        "нет", "не надо", "не хочу", "не так", "не то", "не подходит",
        "именно", "первый", "второй", "третий", "вариант", "раньше", "позже"
    };

    private static readonly string[] TroubleshootingMarkers =
    {
        "ошибка", "не работает", "не запускается", "сломал", "сломалась",
        "исправ", "проблем", "сбой", "не отвечает", "молчит", "не открывается"
    };

    private static readonly string[] CompareMarkers =
    {
        "сравни", "сравнение", "разница", "лучше", "хуже", "плюсы", "минусы",
        "что выбрать", "какой вариант"
    };

    private static readonly string[] ExplainMarkers =
    {
        "почему", "объясни", "расскажи", "что такое", "как работает", "для чего"
    };

    private static readonly string[] CreateMarkers =
    {
        "создай", "сделай", "напиши", "подготовь", "сгенерируй", "разработай"
    };

    private static readonly string[] ModifyMarkers =
    {
        "измени", "исправь", "обнови", "добавь", "удали", "перенеси",
        "настрой", "подключи", "интегрируй", "улучши"
    };

    private static readonly string[] ExecuteMarkers =
    {
        "запусти", "открой", "выполни", "собери", "установи", "экспортируй",
        "импортируй", "сохрани", "переключи", "включи", "останови"
    };

    private static readonly string[] PlanMarkers =
    {
        "план", "по шагам", "по этапам", "сначала", "затем", "после этого",
        "последовательно", "под ключ", "весь проект"
    };

    public static bool IsShortFollowUp(string? message)
    {
        var value = (message ?? "").Trim();
        if (value.Length == 0 || Regex.Matches(value, @"[\p{L}\p{N}]{2,}").Count > 4)
            return false;

        var normalized = Regex.Replace(value.ToLowerInvariant(), @"[^\p{L}\p{N}\s]", " ");
        normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
        return FollowUpMarkers.Any(marker =>
            normalized.Equals(marker, StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith(marker + " ", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsCompactReply(string? message)
    {
        var value = (message ?? "").Trim();
        if (value.Length is 0 or > 200 || value.Contains('?') || value.Contains('？'))
            return false;

        var wordCount = Regex.Matches(value, @"[\p{L}\p{N}]{2,}").Count;
        return wordCount is >= 1 and <= 10;
    }

    public static bool IsContextualFollowUp(string? message, string? priorUserMessage) =>
        !string.IsNullOrWhiteSpace(priorUserMessage) &&
        (IsShortFollowUp(message) || IsCompactReply(message));

    public static AsterIntentAnalysis Analyze(string? message, string? priorUserMessage = null)
    {
        var current = (message ?? "").Trim();
        var isFollowUp = IsContextualFollowUp(current, priorUserMessage);
        var hasPrior = isFollowUp && !string.IsNullOrWhiteSpace(priorUserMessage);
        var effective = hasPrior
            ? priorUserMessage!.Trim() + "\nУточнение пользователя: " + current
            : current;
        var lower = effective.ToLowerInvariant();

        bool HasAny(IEnumerable<string> markers) =>
            markers.Any(marker => lower.Contains(marker, StringComparison.Ordinal));

        var isMultiStep = HasAny(PlanMarkers) ||
            Regex.IsMatch(effective, @"(?:\n\s*[-*•]\s|\n\s*\d+[.)]\s)|(?:;\s*и\s)");

        var kind = HasAny(TroubleshootingMarkers) ? AsterIntentKind.Troubleshoot
            : HasAny(CompareMarkers) ? AsterIntentKind.Compare
            : HasAny(PlanMarkers) ? AsterIntentKind.Plan
            : HasAny(CreateMarkers) ? AsterIntentKind.Create
            : HasAny(ModifyMarkers) ? AsterIntentKind.Modify
            : HasAny(ExecuteMarkers) ? AsterIntentKind.Execute
            : HasAny(ExplainMarkers) ? AsterIntentKind.Explain
            : AsterIntentKind.DirectAnswer;

        var label = kind switch
        {
            AsterIntentKind.Troubleshoot => "ДИАГНОСТИКА И ИСПРАВЛЕНИЕ",
            AsterIntentKind.Compare => "СРАВНЕНИЕ ВАРИАНТОВ",
            AsterIntentKind.Plan => "ПЛАНИРОВАНИЕ",
            AsterIntentKind.Create => "СОЗДАНИЕ НОВОГО РЕЗУЛЬТАТА",
            AsterIntentKind.Modify => "ИЗМЕНЕНИЕ СУЩЕСТВУЮЩЕГО",
            AsterIntentKind.Execute => "ВЫПОЛНЕНИЕ ДЕЙСТВИЯ",
            AsterIntentKind.Explain => "ОБЪЯСНЕНИЕ",
            _ => "ПРЯМОЙ ОТВЕТ"
        };

        var instruction = kind switch
        {
            AsterIntentKind.Troubleshoot => "Сначала установи наблюдаемый симптом и вероятную причину. Не объявляй исправление без проверки; сохраняй уже работающие части.",
            AsterIntentKind.Compare => "Сравни варианты по одинаковым критериям, выдели компромиссы и дай обоснованную рекомендацию.",
            AsterIntentKind.Plan => "Раздели цель на выполнимые этапы, укажи зависимости и начни с ближайшего безопасного действия.",
            AsterIntentKind.Create => "Определи ожидаемый формат результата и создай его, если доступные средства позволяют.",
            AsterIntentKind.Modify => "Сохрани существующее поведение и изменяй только то, что требуется запросом.",
            AsterIntentKind.Execute => "Проверь доступность целевого инструмента, запроси обязательное подтверждение и проверь результат выполнения.",
            AsterIntentKind.Explain => "Объясни причину или принцип простыми словами и привяжи объяснение к вопросу пользователя.",
            _ => "Ответь непосредственно на вопрос, не превращая его без необходимости в план действий."
        };

        var continuation = hasPrior
            ? "Короткое сообщение — продолжение предыдущей просьбы; сохраняй её требования, если пользователь их явно не отменил."
            : "Не считай сообщение продолжением без достаточного контекста.";

        return new AsterIntentAnalysis(kind, hasPrior, isMultiStep, $"ТИП НАМЕРЕНИЯ: {label}.\n{instruction}\n{continuation}");
    }
}
