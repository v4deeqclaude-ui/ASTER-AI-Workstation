using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterLogicVerificationEngineTests
{
    [Fact]
    public void Analyze_DetectsIncorrectRussianNumericRatio()
    {
        var findings = AsterLogicVerificationEngine.Analyze(
            "У Бориса 6 яблок, у Анны 12 яблок: у Бориса в три раза меньше.");

        Assert.Contains(findings, item => item.Contains("фактическое отношение равно 2", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_AcceptsCorrectNumericRatio()
    {
        var findings = AsterLogicVerificationEngine.Analyze(
            "У Бориса 6 яблок, у Анны 12 яблок: у Бориса в два раза меньше.");

        Assert.Empty(findings);
    }

    [Fact]
    public void Analyze_IgnoresRatioWithoutExactlyTwoNumericValues()
    {
        var findings = AsterLogicVerificationEngine.Analyze(
            "В три раза меньше — это не всегда точное описание; пример: 6, 12 и 18.");

        Assert.Empty(findings);
    }

    [Fact]
    public void ResponseQualityGuard_IncludesArithmeticFindings()
    {
        var findings = AsterResponseQualityGuard.Analyze(
            "6 и 12: первое число в три раза меньше второго.");

        Assert.Contains(findings, item => item.Contains("арифметическая ошибка", StringComparison.OrdinalIgnoreCase));
    }
}
