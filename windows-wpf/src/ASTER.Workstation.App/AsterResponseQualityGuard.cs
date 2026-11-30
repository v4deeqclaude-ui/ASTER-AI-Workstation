using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

/// <summary>
/// Evidence-oriented response checks with one bounded local correction attempt.
///
/// The guard never treats its own review as proof that an external action succeeded.
/// </summary>
public sealed record AsterResponseReview(
    string Answer,
    IReadOnlyList<string> Findings,
    bool WasCorrected);

public static class AsterResponseQualityGuard
{
    public static async Task<AsterResponseReview> ReviewAndCorrectAsync(
        string endpoint,
        string model,
        IReadOnlyList<(string Role, string Content)> history,
        string answer,
        CancellationToken cancellationToken = default)
    {
        var initialFindings = Analyze(answer);
        if (initialFindings.Count == 0)
            return new AsterResponseReview(answer, initialFindings, false);

        var reviewHistory = history.ToList();
        reviewHistory.Add(("assistant", answer ?? ""));
        reviewHistory.Add(("user", BuildCorrectionRequest(initialFindings)));
        var corrected = await OllamaChatClient.SendAsync(endpoint, model, reviewHistory, cancellationToken);
        var correctedFindings = Analyze(corrected);
        return IsImproved(answer, corrected)
            ? new AsterResponseReview(corrected, correctedFindings, true)
            : new AsterResponseReview(answer ?? "", initialFindings, false);
    }

    public static bool IsImproved(string? original, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;

        var originalFindings = Analyze(original);
        if (originalFindings.Count == 0) return false;

        // A correction is accepted only when every deterministic warning is cleared.
        // Merely reducing the count could hide one old issue while introducing another.
        return Analyze(candidate).Count == 0;
    }

    public static string BuildCorrectionRequest(IReadOnlyList<string> findings) =>
        "Проведи одну финальную проверку предыдущего ответа и исправь найденные проблемы: " +
        string.Join(" ", findings) + " Не добавляй новые факты и не придумывай результаты. " +
        "Сохраняй исходные ограничения пользователя. Не утверждай, что действие выполнено, " +
        "если это не подтверждено результатом инструмента. Не раскрывай внутренние рассуждения. " +
        "Верни только исправленный ответ для пользователя.";

    private static readonly (string Name, string[] Positive, string[] Negative)[] Contradictions =
    {
        ("completion", new[] { "выполнено", "успешно завершено", "готово" },
            new[] { "не выполнено", "не удалось выполнить", "не завершено" }),
        ("availability", new[] { "доступно", "работает" },
            new[] { "недоступно", "не работает" })
    };

    private static readonly string[] UnsupportedCertainty =
    {
        "гарантирую", "точно исправлено", "полностью проверено", "безошибочно"
    };

    public static IReadOnlyList<string> Analyze(string? answer)
    {
        var findings = new List<string>();
        if (string.IsNullOrWhiteSpace(answer))
        {
            findings.Add("Пустой ответ: результат для пользователя отсутствует.");
            return findings;
        }

        var normalized = Regex.Replace(answer.ToLowerInvariant().Replace('ё', 'е'), @"\s+", " ");
        foreach (var item in Contradictions)
        {
            var hasNegative = item.Negative.Any(x => normalized.Contains(x, StringComparison.Ordinal));
            var positiveScanText = normalized;
            foreach (var negativePhrase in item.Negative)
                positiveScanText = positiveScanText.Replace(negativePhrase, " ", StringComparison.Ordinal);
            var hasPositive = item.Positive.Any(x => positiveScanText.Contains(x, StringComparison.Ordinal));
            if (hasPositive && hasNegative)
                findings.Add($"Возможное противоречие в утверждениях о состоянии: {item.Name}.");
        }

        var verificationScanText = normalized
            .Replace("не проверено", " ", StringComparison.Ordinal)
            .Replace("не проверял", " ", StringComparison.Ordinal)
            .Replace("не подтверждено", " ", StringComparison.Ordinal)
            .Replace("не подтвержден", " ", StringComparison.Ordinal)
            .Replace("не подтверждалось", " ", StringComparison.Ordinal);
        var hasPositiveVerification = Regex.IsMatch(
            verificationScanText,
            @"\b(?:проверено|проверен|проверена|проверены|проверил|проверили|прошла проверку|прошли проверку|проверка пройдена|тесты пройдены|подтверждено|подтверждаю|подтвердили|есть подтверждение)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        if (UnsupportedCertainty.Any(x => normalized.Contains(x, StringComparison.Ordinal)) &&
            !hasPositiveVerification)
            findings.Add("Категоричное утверждение не сопровождается положительным свидетельством проверки или подтверждения.");

        if (normalized.Contains("выполнено и проверено", StringComparison.Ordinal) &&
            (normalized.Contains("не подтвержден", StringComparison.Ordinal) ||
             normalized.Contains("не удалось", StringComparison.Ordinal)))
            findings.Add("Заявление о проверенном успехе соседствует с сообщением об отсутствии подтверждения или ошибке.");

        findings.AddRange(AsterLogicVerificationEngine.Analyze(answer));
        return findings;
    }

    public static string BuildSelfReviewGuidance() =>
        "Перед отправкой ответа проверь: (а) соответствует ли он последней просьбе и контексту; " +
        "(б) не противоречат ли друг другу выводы; (в) отделены ли факты от предположений; " +
        "(г) подтверждены ли заявления о выполненных действиях реальными результатами инструментов; " +
        "(д) не пропущены ли важные ограничения. Исправь найденные несоответствия до ответа. " +
        "Не заявляй, что проводил внешнюю проверку, если её не было.";
}
