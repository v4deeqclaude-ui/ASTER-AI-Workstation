using System.Text.RegularExpressions;
using ASTER.Workstation.Data.Database;

namespace ASTER.Workstation.App;

public sealed record AsterAdaptiveRuleCandidate(
    string Rule,
    string Evidence,
    double Confidence);

/// <summary>
/// Learns only explicit, durable user preferences and corrections.
/// It deliberately ignores ordinary one-off requests.
/// </summary>
public static class AsterAdaptiveLearningService
{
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

        if (Regex.IsMatch(instruction, @"^(это|так|всё|все|его|её|их|этого|такое|делай так|не делай так|продолжай так|то же самое)\s*[.!]*$", RegexOptions.IgnoreCase))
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

        return new AsterAdaptiveRuleCandidate(rule, message.Trim(), 0.96);
    }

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

        var existing = await AsterMemoryService.GetAllAsync(database);
        var duplicate = existing.Any(item =>
            string.Equals(item.Status, "active", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.Category, "Адаптивные правила", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.SourceExcerpt, candidate.Evidence, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
            return 0;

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
            supersedesId: null,
            embedding: embedding,
            embeddingModel: embeddingModel);

        return 1;
    }
}
