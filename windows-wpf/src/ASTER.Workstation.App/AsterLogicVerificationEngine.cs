using System.Globalization;
using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

/// <summary>
/// Conservative deterministic checks for explicit numeric ratio claims.
/// This is a guardrail for obvious contradictions, not a general theorem prover.
/// </summary>
public static class AsterLogicVerificationEngine
{
    private static readonly Regex RatioClaim = new(
        @"\bв\s+(?<factor>\d+(?:[.,]\d+)?|один|одна|одно|двух|две|два|трех|трёх|три|четырех|четырёх|четыре|пяти|пять|шести|шесть|семи|семь|восьми|восемь|девяти|девять|десяти|десять)\s+раз(?:а)?\s+(?<direction>меньше|больше)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Number = new(
        @"(?<![\p{L}\d])\d+(?:[.,]\d+)?(?![\p{L}\d])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly IReadOnlyDictionary<string, double> NumberWords =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["один"] = 1, ["одна"] = 1, ["одно"] = 1,
            ["двух"] = 2, ["две"] = 2, ["два"] = 2,
            ["трех"] = 3, ["трёх"] = 3, ["три"] = 3,
            ["четырех"] = 4, ["четырёх"] = 4, ["четыре"] = 4,
            ["пяти"] = 5, ["пять"] = 5, ["шести"] = 6, ["шесть"] = 6,
            ["семи"] = 7, ["семь"] = 7, ["восьми"] = 8, ["восемь"] = 8,
            ["девяти"] = 9, ["девять"] = 9, ["десяти"] = 10, ["десять"] = 10
        };

    public static IReadOnlyList<string> Analyze(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
            return Array.Empty<string>();

        var findings = new List<string>();
        foreach (var sentence in Regex.Split(answer, @"(?<=[.!?])\s+|\r?\n"))
        {
            var claim = RatioClaim.Match(sentence);
            if (!claim.Success) continue;

            var numbers = Number.Matches(sentence)
                .Select(match => double.TryParse(
                    match.Value.Replace(',', '.'),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var value) ? (double?)value : null)
                .Where(value => value.HasValue && value.Value > 0)
                .Select(value => value!.Value)
                .ToArray();

            if (numbers.Length != 2) continue;

            var factorText = claim.Groups["factor"].Value;
            var expectedRatio = NumberWords.TryGetValue(factorText, out var wordValue)
                ? wordValue
                : double.TryParse(factorText.Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var parsed) ? parsed : 0d;

            if (expectedRatio <= 0) continue;
            var actualRatio = Math.Max(numbers[0], numbers[1]) / Math.Min(numbers[0], numbers[1]);
            if (Math.Abs(actualRatio - expectedRatio) > 0.0001)
            {
                findings.Add(
                    $"Возможная арифметическая ошибка: в предложении указано отношение «в {factorText} раза {claim.Groups["direction"].Value}», " +
                    $"но для чисел {numbers[0].ToString(CultureInfo.InvariantCulture)} и {numbers[1].ToString(CultureInfo.InvariantCulture)} фактическое отношение равно {actualRatio.ToString("0.##", CultureInfo.InvariantCulture)}.");
            }
        }

        return findings;
    }
}
