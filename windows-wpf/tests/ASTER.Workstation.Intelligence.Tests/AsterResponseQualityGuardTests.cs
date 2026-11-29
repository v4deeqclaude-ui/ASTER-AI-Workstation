using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterResponseQualityGuardTests
{
    [Fact]
    public void Analyze_ReportsEmptyAnswer()
    {
        Assert.Contains(AsterResponseQualityGuard.Analyze(""), item => item.Contains("Пустой ответ"));
    }

    [Fact]
    public void Analyze_DetectsConflictingCompletionClaims()
    {
        var findings = AsterResponseQualityGuard.Analyze("Задание выполнено, но не завершено.");

        Assert.Contains(findings, item => item.Contains("completion", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_DoesNotTreatNegatedVerificationAsEvidence()
    {
        var findings = AsterResponseQualityGuard.Analyze("Гарантирую, что задача полностью готова, но результат не проверено.");

        Assert.Contains(findings, item => item.Contains("положительным свидетельством", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_AcceptsExplicitPositiveVerificationEvidence()
    {
        var findings = AsterResponseQualityGuard.Analyze("Гарантирую: сборка проверена, тесты пройдены.");

        Assert.DoesNotContain(findings, item => item.Contains("положительным свидетельством", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_FlagsSuccessClaimCombinedWithMissingEvidence()
    {
        var findings = AsterResponseQualityGuard.Analyze(
            "Выполнено и проверено, однако результат не подтверждён.");

        Assert.Contains(findings, item => item.Contains("проверенном успехе", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IsImproved_AcceptsOnlyACompletelyCleanCorrection()
    {
        const string original = "Задание выполнено, но не завершено.";
        const string corrected = "Задание пока не завершено. Действие не выполнено.";

        Assert.True(AsterResponseQualityGuard.IsImproved(original, corrected));
    }

    [Fact]
    public void IsImproved_RejectsCorrectionThatLeavesAnyFinding()
    {
        const string original = "Задание выполнено, но не завершено.";
        const string stillContradictory = "Задание успешно завершено, но не завершено.";

        Assert.False(AsterResponseQualityGuard.IsImproved(original, stillContradictory));
    }

    [Fact]
    public void IsImproved_RejectsEmptyCandidate()
    {
        Assert.False(AsterResponseQualityGuard.IsImproved("Гарантирую успех.", ""));
    }

    [Fact]
    public void BuildCorrectionRequestPreservesEvidenceAndSafetyConstraints()
    {
        var request = AsterResponseQualityGuard.BuildCorrectionRequest(
            new[] { "Не подтверждён фактический результат." });

        Assert.Contains("Не добавляй новые факты", request);
        Assert.Contains("Не утверждай, что действие выполнено", request);
        Assert.Contains("Сохраняй исходные ограничения пользователя", request);
    }

    [Fact]
    public async Task ReviewAndCorrectAsync_DoesNotCallModelWhenAnswerIsAlreadyClean()
    {
        var history = new List<(string Role, string Content)> { ("user", "Привет") };
        var result = await AsterResponseQualityGuard.ReviewAndCorrectAsync(
            "http://127.0.0.1:1", "unused", history, "Привет! Чем помочь?");

        Assert.False(result.WasCorrected);
        Assert.Empty(result.Findings);
        Assert.Equal("Привет! Чем помочь?", result.Answer);
    }
}
