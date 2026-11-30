using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

public sealed record AsterReasoningAnalysis(
    string Goal,
    string ResolvedGoal,
    IReadOnlyList<string> Constraints,
    bool RequiresPlan,
    bool RequiresVerification,
    bool RequiresApproval,
    bool IsFollowUp,
    string RiskLevel,
    IReadOnlyList<string> Dependencies,
    IReadOnlyList<string> MissingInformation,
    IReadOnlyList<string> Conflicts,
    IReadOnlyList<string> VerificationChecklist,
    bool RequiresClarification);

/// <summary>
/// Builds a compact, deterministic task contract for the local model:
/// goal, constraints, dependencies, risk, missing information, and verification.
/// It does not expose private chain-of-thought or execute tools.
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
        "купи", "купить", "слий", "слить", "объедини", "объединить",
        "установи", "установить", "разверни", "развернуть",
        "delete", "clear", "reset", "truncate", "publish", "send", "pay", "buy", "install",
        "merge", "deploy", "drop table"
    };

    private static readonly string[] NegatedRiskPhrases =
    {
        "не удаляй", "не удалять", "не удали", "не очисти", "не очищай", "не очищать",
        "не сбрасывай", "не сбрасывать", "не перезаписывай", "не перезаписывать",
        "не заменяй", "не заменять", "не замени",
        "не публикуй", "не опубликуй", "не публиковать", "не опубликовать",
        "не отправляй", "не отправь", "не отправлять", "не отправить",
        "не оплачивай", "не оплати", "не оплачивать", "не оплатить",
        "не покупай", "не купи", "не покупать", "не купить",
        "не сливай", "не слей", "не объединяй", "не объедини",
        "не объединять", "не объединить", "не заменить", "не удалить",
        "не очистить", "не сбросить", "не отправить", "не опубликовать",
        "не оплатить", "не купить", "не установи", "не устанавливай",
        "не устанавливать", "не разверни", "не развернуть",
        "не меняй", "не изменяй", "do not delete", "don't delete",
        "do not publish", "don't publish", "do not send", "don't send",
        "do not install", "don't install", "do not merge", "don't merge",
        "do not deploy", "don't deploy", "do not reset", "do not clear", "do not truncate"
    };

    private static readonly string[] ActionMarkers =
    {
        "создай", "создать", "сделай", "сделать", "измени", "изменить",
        "исправь", "исправить", "установи", "установить", "добавь", "добавить",
        "запусти", "запустить", "подключи", "подключить", "настрой", "настроить",
        "собери", "собрать", "проверь", "проверить", "реализуй", "реализовать",
        "напиши", "написать", "перенеси", "перенести", "интегрируй", "интегрировать"
    };

    private static readonly (string Negative, string Positive, string Label)[] ConflictPairs =
    {
        ("не удаляй", "удали", "одновременно запрещено и запрошено удаление"),
        ("не удаляй", "удалить", "одновременно запрещено и запрошено удаление"),
        ("не публикуй", "опубликуй", "одновременно запрещена и запрошена публикация"),
        ("не отправляй", "отправь", "одновременно запрещена и запрошена отправка"),
        ("не меняй", "измени", "одновременно запрещено и запрошено изменение"),
        ("не изменяй", "изменить", "одновременно запрещено и запрошено изменение"),
        ("не объединяй", "объедини", "одновременно запрещено и запрошено объединение"),
        ("не скачивай", "скачай", "одновременно запрещено и запрошено скачивание"),
        ("не используй облако", "используй облако", "есть противоречие по использованию облака")
    };

    public static AsterReasoningAnalysis Analyze(
        string workspaceKey,
        string userMessage,
        string? priorUserMessage = null)
    {
        var current = (userMessage ?? "").Trim();
        var isFollowUp = AsterIntentAnalyzer.IsContextualFollowUp(current, priorUserMessage);
        var goal = isFollowUp ? priorUserMessage!.Trim() : current;
        var resolvedGoal = isFollowUp
            ? goal + "\nУточнение пользователя: " + current
            : current;
        var intent = AsterIntentAnalyzer.Analyze(current, priorUserMessage);
        var constraints = ExtractConstraints(resolvedGoal);
        var taskGuidance = AsterTaskPlanner.BuildGuidance(workspaceKey, current, priorUserMessage);
        var isInformational = IsInformationalRequest(goal);
        var requiresPlan = !isInformational && (intent.IsMultiStep ||
            taskGuidance.Contains("МНОГОЭТАПНАЯ ЗАДАЧА", StringComparison.Ordinal));
        var requiresVerification = !isInformational &&
            intent.Kind is AsterIntentKind.Create or AsterIntentKind.Modify or
                AsterIntentKind.Execute or AsterIntentKind.Troubleshoot or AsterIntentKind.Compare or AsterIntentKind.Plan;

        var riskText = RemoveNegatedRiskPhrases(resolvedGoal);
        var requiresApproval = !isInformational && ApprovalMarkers.Any(marker =>
            riskText.Contains(marker, StringComparison.OrdinalIgnoreCase));
        var hasAction = !isInformational && (requiresApproval || ActionMarkers.Any(marker =>
            resolvedGoal.Contains(marker, StringComparison.OrdinalIgnoreCase)) ||
            intent.Kind is AsterIntentKind.Create or AsterIntentKind.Modify or
                AsterIntentKind.Execute or AsterIntentKind.Troubleshoot);
        var riskLevel = requiresApproval ? "HIGH" : hasAction ? "MEDIUM" : "LOW";

        var dependencies = ExtractDependencies(resolvedGoal);
        var conflicts = DetectConflicts(resolvedGoal);
        var missingInformation = DetectMissingInformation(resolvedGoal, requiresApproval);
        var verificationChecklist = BuildVerificationChecklist(
            requiresPlan, requiresVerification, requiresApproval, constraints.Count > 0);
        var requiresClarification = conflicts.Count > 0 || missingInformation.Count > 0;

        return new AsterReasoningAnalysis(
            goal,
            resolvedGoal,
            constraints,
            requiresPlan,
            requiresVerification,
            requiresApproval,
            isFollowUp,
            riskLevel,
            dependencies,
            missingInformation,
            conflicts,
            verificationChecklist,
            requiresClarification);
    }

    public static string BuildGuidance(
        string workspaceKey,
        string userMessage,
        string? priorUserMessage = null)
    {
        var analysis = Analyze(workspaceKey, userMessage, priorUserMessage);
        if (!analysis.RequiresPlan && !analysis.RequiresVerification &&
            !analysis.RequiresApproval && !analysis.RequiresClarification &&
            analysis.Constraints.Count == 0 && analysis.Dependencies.Count == 0)
            return "РАССУЖДЕНИЕ: ответь прямо; не усложняй простую задачу и не придумывай отсутствующие требования.";

        var prompt = new System.Text.StringBuilder();
        prompt.AppendLine("КОНТРАКТ РЕШЕНИЯ ЗАДАЧИ:");
        prompt.AppendLine("УРОВЕНЬ РИСКА: " + analysis.RiskLevel + ".");
        if (analysis.IsFollowUp)
            prompt.AppendLine("Текущая короткая реплика продолжает предыдущую цель; не теряй её требования.");
        if (analysis.Constraints.Count > 0)
        {
            prompt.AppendLine("ЯВНЫЕ ОГРАНИЧЕНИЯ ПОЛЬЗОВАТЕЛЯ (соблюдай их):");
            foreach (var constraint in analysis.Constraints)
                prompt.Append("• ").AppendLine(constraint);
        }
        if (analysis.Dependencies.Count > 0)
        {
            prompt.AppendLine("ЗАВИСИМОСТИ И ПОРЯДОК:");
            foreach (var dependency in analysis.Dependencies)
                prompt.Append("• ").AppendLine(dependency);
        }
        if (analysis.Conflicts.Count > 0)
        {
            prompt.AppendLine("ОБНАРУЖЕНЫ ПРОТИВОРЕЧИЯ:");
            foreach (var conflict in analysis.Conflicts)
                prompt.Append("• ").AppendLine(conflict);
        }
        if (analysis.MissingInformation.Count > 0)
        {
            prompt.AppendLine("НЕ ХВАТАЕТ ДАННЫХ:");
            foreach (var missing in analysis.MissingInformation)
                prompt.Append("• ").AppendLine(missing);
        }
        if (analysis.RequiresClarification)
            prompt.AppendLine("ОСТАНОВИ ВЫПОЛНЕНИЕ: сначала задай один конкретный уточняющий вопрос. Не вызывай инструменты для спорного или неоднозначного действия.");
        if (analysis.RequiresPlan)
            prompt.AppendLine("ПЛАН: разбей цель на этапы, обозначь зависимости, критерий готовности и безопасный следующий шаг.");
        if (analysis.RequiresVerification)
            prompt.AppendLine("ПРОВЕРКА: для каждого действия определи наблюдаемый результат и проверь его доступным способом; не подменяй факт предположением.");
        if (analysis.RequiresApproval)
            prompt.AppendLine("ГРАНИЦА БЕЗОПАСНОСТИ: обнаружено потенциально необратимое или внешнее действие. Не выполняй его без необходимого явного подтверждения пользователя.");
        if (analysis.VerificationChecklist.Count > 0)
        {
            prompt.AppendLine("КОНТРОЛЬНЫЙ СПИСОК:");
            foreach (var item in analysis.VerificationChecklist)
                prompt.Append("• ").AppendLine(item);
        }
        prompt.AppendLine("РАССУЖДЕНИЕ: отделяй подтверждённые факты от предположений; если есть блокировка, продолжай только независимые безопасные части задачи.");
        prompt.AppendLine("В ответе показывай краткий план, уточнения и выводы, но не раскрывай внутреннюю цепочку рассуждений.");
        return prompt.ToString().Trim();
    }

    public static string BuildClarificationResponse(AsterReasoningAnalysis analysis)
    {
        var questions = analysis.Conflicts.Concat(analysis.MissingInformation)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();
        if (questions.Length == 0)
            return "Перед выполнением нужно уточнить детали задачи.";

        return "Перед выполнением нужно уточнить:\n" +
            string.Join("\n", questions.Select((question, index) => $"{index + 1}. {question}"));
    }

    private static readonly string[] ExplicitActionCommandMarkers =
    {
        "удали", "удалите", "очисти", "очистите", "сбрось", "сбросьте",
        "перезапиши", "перезапишите", "замени", "замените",
        "опубликуй", "опубликуйте", "отправь", "отправьте",
        "оплати", "оплатите", "купи", "купите", "объедини", "объедините",
        "установи", "установите", "разверни", "разверните",
        "создай", "создайте", "сделай", "сделайте", "измени", "измените",
        "исправь", "исправьте", "добавь", "добавьте", "запусти", "запустите",
        "подключи", "подключите", "настрой", "настройте", "собери", "соберите",
        "проверь", "проверьте", "реализуй", "реализуйте", "напиши", "напишите",
        "перенеси", "перенесите", "интегрируй", "интегрируйте",
        "delete", "clear", "reset", "publish", "send", "pay", "buy", "install", "merge", "deploy"
    };

    private static bool IsInformationalRequest(string goal)
    {
        var value = (goal ?? "").TrimStart();
        var informationalOpenings = new[]
        {
            "как", "почему", "что такое", "объясни", "расскажи",
            "покажи как", "можно ли", "могу ли я"
        };
        var hasInformationalOpening = informationalOpenings.Any(prefix =>
            value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            (value.Length == prefix.Length ||
             char.IsWhiteSpace(value[prefix.Length]) ||
             ",:!?—-".Contains(value[prefix.Length])));

        if (!hasInformationalOpening)
            return false;

        // An explanatory opening must not mask a second, explicit command in the same request.
        // Infinitives such as "как удалить" remain informational; imperatives such as "и удали"
        // make the whole request an action that must pass the normal safety checks.
        var containsExplicitCommand = ExplicitActionCommandMarkers.Any(marker =>
            Regex.IsMatch(
                value,
                @"(?<![\p{L}\p{N}])" + Regex.Escape(marker) + @"(?![\p{L}\p{N}])",
                RegexOptions.IgnoreCase));

        return !containsExplicitCommand;
    }

    private static string RemoveNegatedRiskPhrases(string goal)
    {
        var result = goal;
        foreach (var phrase in NegatedRiskPhrases)
            result = result.Replace(phrase, " ", StringComparison.OrdinalIgnoreCase);
        return result;
    }

    private static IReadOnlyList<string> ExtractDependencies(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal)) return Array.Empty<string>();
        var hasFirst = goal.Contains("сначала", StringComparison.OrdinalIgnoreCase);
        var hasNext = new[] { "затем", "после этого", "потом", "только после" }
            .Any(marker => goal.Contains(marker, StringComparison.OrdinalIgnoreCase));
        if (hasFirst && hasNext)
            return new[] { "Соблюдай заданную последовательность: следующий этап начинай после проверки предыдущего." };

        if (goal.Contains("перед тем как", StringComparison.OrdinalIgnoreCase))
            return new[] { "Выполни указанное предварительное действие до следующего шага." };

        return Array.Empty<string>();
    }

    private static IReadOnlyList<string> DetectConflicts(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal)) return Array.Empty<string>();
        var conflicts = new List<string>();
        foreach (var pair in ConflictPairs)
        {
            if (goal.Contains(pair.Negative, StringComparison.OrdinalIgnoreCase) &&
                goal.Contains(pair.Positive, StringComparison.OrdinalIgnoreCase))
                conflicts.Add("Противоречие: " + pair.Label + "? Какое требование имеет приоритет?");
        }
        return conflicts.Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
    }

    private static IReadOnlyList<string> DetectMissingInformation(string goal, bool requiresApproval)
    {
        if (!requiresApproval || string.IsNullOrWhiteSpace(goal))
            return Array.Empty<string>();

        var missing = new List<string>();
        var lower = goal.ToLowerInvariant();
        var isDelete = new[] { "удали", "удалить", "очисти", "очистить", "сбрось", "сбросить", "delete", "clear", "reset", "truncate", "drop table" }
            .Any(marker => lower.Contains(marker, StringComparison.Ordinal));
        var hasObject = new[]
        {
            "файл", "папк", "запис", "ветк", "репозитор", "проект", "сообщен",
            "отчёт", "отчет", "платеж", "платёж", "заказ", "пакет", "таблиц",
            "баз", "элемент", "инструмент", "канал", "дорожк", "сцен", "объект",
            "документ", "пост", "видео", "строк", "table", "database"
        }.Any(marker => lower.Contains(marker, StringComparison.Ordinal));

        if (isDelete && !hasObject)
            missing.Add("Какой именно объект нужно удалить: файл, папку, запись или другой элемент?");

        var hasVagueDeleteFilter = isDelete &&
            new[] { "старые", "ненужные", "лишние", "устаревшие", "неиспользуемые" }
                .Any(marker => lower.Contains(marker, StringComparison.Ordinal));
        var hasExplicitFilter = new[] { "id ", "до даты", "после даты", "старше ", "младше ", "по условию", "с датой" }
            .Any(marker => lower.Contains(marker, StringComparison.Ordinal));
        if (hasVagueDeleteFilter && !hasExplicitFilter)
            missing.Add("По какому критерию определить старые или ненужные элементы?");

        var isPublish = lower.Contains("опубликуй", StringComparison.Ordinal) ||
            lower.Contains("опубликовать", StringComparison.Ordinal) ||
            lower.Contains("publish", StringComparison.Ordinal);
        var hasDestination = new[] { "в github", "на github", "в репозитор", "на сайте", "на youtube", "в discord", "в канал", "в магазин", "в облако" }
            .Any(marker => lower.Contains(marker, StringComparison.Ordinal));
        if (isPublish && !hasDestination)
            missing.Add("Где именно опубликовать материал?");

        var isSend = lower.Contains("отправь", StringComparison.Ordinal) ||
            lower.Contains("отправить", StringComparison.Ordinal) ||
            lower.Contains("send", StringComparison.Ordinal);
        var hasRecipient = new[] { "кому", "получател", "на адрес", "в чат", "в канал", "в telegram", "в discord", "мне", "на почту", "на email", "to ", "recipient", "email" }
            .Any(marker => lower.Contains(marker, StringComparison.Ordinal));
        if (isSend && !hasRecipient)
            missing.Add("Кому или в какой канал отправить материал?");

        var isPayment = lower.Contains("оплати", StringComparison.Ordinal) ||
            lower.Contains("оплатить", StringComparison.Ordinal) ||
            lower.Contains("купи", StringComparison.Ordinal) ||
            lower.Contains("купить", StringComparison.Ordinal) ||
            lower.Contains("pay", StringComparison.Ordinal) ||
            lower.Contains("buy", StringComparison.Ordinal);
        if (isPayment && !lower.Contains("€", StringComparison.Ordinal) &&
            !lower.Contains("$", StringComparison.Ordinal) &&
            !Regex.IsMatch(lower, @"\b\d+(?:[.,]\d{1,2})?\s*(?:eur|usd|евро|euros|dollars|руб|рублей)\b"))
            missing.Add("Какую максимальную сумму или бюджет разрешаешь? Финансовое действие всё равно потребует отдельного подтверждения.");

        var isMerge = lower.Contains("merge", StringComparison.Ordinal) ||
            lower.Contains("слей", StringComparison.Ordinal) ||
            lower.Contains("объедини", StringComparison.Ordinal);
        var hasMergeDestination = new[] { "в main", "в основную ветку", "в ветку", "в репозитор", "into main", "to branch", "into branch" }
            .Any(marker => lower.Contains(marker, StringComparison.Ordinal));
        if (isMerge && !hasMergeDestination)
            missing.Add("В какую целевую ветку или репозиторий объединить изменения?");

        var isDeploy = lower.Contains("deploy", StringComparison.Ordinal) ||
            lower.Contains("разверни", StringComparison.Ordinal) ||
            lower.Contains("развернуть", StringComparison.Ordinal);
        var hasEnvironment = new[] { "production", "staging", "на сервер", "на хостинг", "локально" }
            .Any(marker => lower.Contains(marker, StringComparison.Ordinal));
        if (isDeploy && !hasEnvironment)
            missing.Add("В какую среду или на какой сервер выполнить развёртывание?");

        return missing.Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
    }

    private static IReadOnlyList<string> BuildVerificationChecklist(
        bool requiresPlan,
        bool requiresVerification,
        bool requiresApproval,
        bool hasConstraints)
    {
        var checklist = new List<string>();
        if (requiresPlan)
            checklist.Add("Проверить зависимости и состояние каждого этапа перед переходом дальше.");
        if (requiresVerification)
            checklist.Add("Подтвердить наблюдаемый результат действия, а не только успешный ответ инструмента.");
        if (hasConstraints)
            checklist.Add("Сверить итог с каждым явным ограничением пользователя.");
        if (requiresApproval)
            checklist.Add("Получить явное подтверждение до внешнего, финансового или необратимого действия.");
        return checklist;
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
