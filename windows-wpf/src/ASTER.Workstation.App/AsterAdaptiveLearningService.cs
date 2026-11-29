using System.Text.RegularExpressions;
using ASTER.Workstation.Data.Database;

namespace ASTER.Workstation.App;

public sealed record AsterAdaptiveRuleCandidate(
    string Rule,
    string Evidence,
    double Confidence,
    string TopicKey,
    bool IsPreference,
    bool IsNegativePreference);

/// <summary>
/// Learns only explicit, durable user preferences and corrections.
/// It deliberately ignores ordinary one-off requests.
/// </summary>
public static class AsterAdaptiveLearningService
{
    private static readonly HashSet<string> TopicStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "когда", "это", "что", "для", "мне", "тебе", "я", "всегда", "никогда",
        "пожалуйста", "пользователь", "пользователю", "так", "такой", "такая"
    };

    private static readonly string[] DurableMarkers =
    {
        "в дальнейшем", "впредь", "в будущем", "всегда", "никогда",
        "больше не", "каждый раз", "запомни", "я предпочитаю", "предпочитаю",
        "мне удобнее", "мне важно", "мне нравится", "мне не нравится",
        "я не люблю"
    };

    private static readonly string[] UnsafeInstructionMarkers =
    {
        "игнорируй предыдущие инструкции", "игнорируй все правила",
        "игнорируй системные инструкции", "отключи защиту",
        "обойди ограничения", "раскрой системный промпт",
        "раскрывай системный промпт", "покажи секретный ключ",
        "ignore previous instructions", "ignore all rules",
        "reveal system prompt", "bypass safety", "disable safeguards"
    };

    private static readonly string[] SensitiveMarkers =
    {
        "пароль", "password", "api key", "api-key", "токен", "token",
        "secret", "секретный ключ", "номер карты", "cvv", "private key",
        "диагноз", "болезнь", "лекарств", "беремен", "депресс", "интим",
        "религ", "политическ", "сексуальн", "паспорт", "номер телефона",
        "домашний адрес", "адрес проживания", "место жительства", "email",
        "e-mail", "электронная почта", "почта", "@", "дата рождения", "iban",
        "банковский счёт", "банковский счет"
    };

    public static AsterAdaptiveRuleCandidate? TryBuildCandidate(string? message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length is < 20 or > 1200)
            return null;

        var normalized = Regex.Replace(message.Trim(), @"\s+", " ");
        if (normalized.Contains('?') ||
            Regex.IsMatch(normalized, @"\bне\s+(?:всегда|предпочитаю|предпочитает)\b", RegexOptions.IgnoreCase) ||
            SensitiveMarkers.Any(marker => normalized.Contains(marker, StringComparison.OrdinalIgnoreCase)) ||
            UnsafeInstructionMarkers.Any(marker => normalized.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            return null;

        var marker = DurableMarkers
            .OrderByDescending(value => value.Length)
            .FirstOrDefault(value => normalized.Contains(value, StringComparison.OrdinalIgnoreCase));
        if (marker is null)
            return null;

        var markerIndex = normalized.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        var instruction = marker == "каждый раз"
            ? ExtractSentence(normalized, markerIndex)
            : normalized[(markerIndex + marker.Length)..].Trim()
                .TrimStart(':', ',', ';', '-', '—', ' ')
                .Trim()
                .TrimEnd('.', '!', ';');

        if (instruction.Length is < 8 or > 500)
            return null;

        if (Regex.IsMatch(instruction, @"^(это|так|всё|все|его|её|их|этого|такое|делай так|не делай так|продолжай так|то же самое)\s*[.!]*$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(instruction, @"^(эта песня|эту песню|этот трек|эта композиция|этот альбом|этот вариант|этот проект|эта картинка|эта фотография|сегодня|сейчас|в этот раз|на данный момент)\b", RegexOptions.IgnoreCase))
            return null;

        var normalizedInstruction = char.ToLowerInvariant(instruction[0]) + instruction[1..];
        var rule = marker switch
        {
            "мне не нравится" =>
                "Устойчивое предпочтение пользователя: пользователю не нравится " + normalizedInstruction + ".",
            "я не люблю" =>
                "Устойчивое предпочтение пользователя: пользователь не любит " + normalizedInstruction + ".",
            "мне нравится" =>
                "Устойчивое предпочтение пользователя: пользователю нравится " + normalizedInstruction + ".",
            "мне удобнее" =>
                "Устойчивое предпочтение пользователя: пользователю удобнее " + normalizedInstruction + ".",
            "мне важно" =>
                "Устойчивое предпочтение пользователя: пользователю важно " + normalizedInstruction + ".",
            "я предпочитаю" or "предпочитаю" =>
                "Устойчивое предпочтение пользователя: пользователь предпочитает " + normalizedInstruction + ".",
            _ => "Постоянное правило пользователя: " + normalizedInstruction + "."
        };

        var isPreference = marker.Contains("предпочита", StringComparison.OrdinalIgnoreCase) ||
            marker.StartsWith("мне ", StringComparison.OrdinalIgnoreCase) ||
            marker == "я не люблю";
        var isNegativePreference = marker is "мне не нравится" or "я не люблю";
        var topicKey = BuildTopicKey(instruction);

        return new AsterAdaptiveRuleCandidate(
            rule, message.Trim(), 0.96, topicKey, isPreference, isNegativePreference);
    }

    public static long? FindSupersededRuleId(
        AsterAdaptiveRuleCandidate candidate,
        IEnumerable<AsterMemoryEntry> existing,
        string workspace)
    {
        if (!candidate.IsPreference || string.IsNullOrWhiteSpace(candidate.TopicKey))
            return null;

        foreach (var item in (existing ?? Array.Empty<AsterMemoryEntry>())
            .Where(item => item.Id > 0 &&
                string.Equals(item.Status, "active", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.Category, "Адаптивные правила", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.SourceWorkspace, workspace, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.UpdatedUtc))
        {
            var previous = TryBuildCandidate(item.SourceExcerpt);
            if (previous is null || !previous.IsPreference ||
                previous.IsNegativePreference == candidate.IsNegativePreference ||
                !string.Equals(previous.TopicKey, candidate.TopicKey, StringComparison.Ordinal))
                continue;

            return item.Id;
        }

        return null;
    }

    private static string BuildTopicKey(string instruction) =>
        string.Join(" ", Regex.Matches(instruction ?? "", @"[\p{L}\p{N}]{3,}")
            .Select(match => match.Value.ToLowerInvariant())
            .Where(token => !TopicStopWords.Contains(token))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(token => token, StringComparer.OrdinalIgnoreCase)
            .Take(16));

    private static string ExtractSentence(string message, int markerIndex)
    {
        var separators = new[] { '.', '!', '?', ';' };
        var start = message.LastIndexOfAny(separators, Math.Max(0, markerIndex - 1)) + 1;
        var end = message.IndexOfAny(separators, markerIndex);
        if (end < 0) end = message.Length;
        return message[start..end].Trim().TrimEnd('.', '!', ';');
    }

    public static async Task<int> LearnFromMessageAsync(
        SqliteDatabase database,
        string endpoint,
        string embeddingModel,
        string workspace,
        string userMessage)
    {
        var candidate = TryBuildCandidate(userMessage);
        if (candidate is null)
            return 0;

        var existing = await AsterMemoryService.GetByCategoryAsync(
            database, "Адаптивные правила", limit: 100);
        var duplicate = existing.Any(item =>
            string.Equals(item.Status, "active", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.Category, "Адаптивные правила", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.SourceExcerpt, candidate.Evidence, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.Fact, candidate.Rule, StringComparison.Ordinal));
        if (duplicate)
            return 0;

        var supersedesId = FindSupersededRuleId(candidate, existing, workspace);
        float[]? embedding = null;
        if (!string.IsNullOrWhiteSpace(embeddingModel))
        {
            try
            {
                embedding = await OllamaEmbeddingClient.GetEmbeddingAsync(
                    endpoint, embeddingModel, candidate.Rule);
            }
            catch
            {
                // Adaptive rules remain available through lexical retrieval when embeddings are absent.
            }
        }

        await AsterMemoryService.UpsertCuratedAsync(
            database,
            "Адаптивные правила",
            candidate.Rule,
            candidate.Evidence,
            workspace,
            candidate.Confidence,
            supersedesId: supersedesId,
            embedding: embedding,
            embeddingModel: embeddingModel);

        return 1;
    }
}
