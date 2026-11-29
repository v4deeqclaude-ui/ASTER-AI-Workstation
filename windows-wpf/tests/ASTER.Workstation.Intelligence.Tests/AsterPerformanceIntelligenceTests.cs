using System.IO;
using ASTER.Workstation.App;
using ASTER.Workstation.Data.Database;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterPerformanceIntelligenceTests
{
    [Theory]
    [InlineData("Привет!", false)]
    [InlineData("Спасибо большое.", false)]
    [InlineData("Да", false)]
    [InlineData("Что мы решили по проекту?", true)]
    [InlineData("Как меня зовут?", true)]
    [InlineData("Проанализируй сцену Unity", true)]
    public void ShouldUseSemanticMemory_RoutesSimpleAndContextualRequests(
        string message, bool expected)
    {
        Assert.Equal(expected, AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
            message, "CHAT", isFollowUp: false, hasActiveTask: false) ||
            (expected && AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
                message, "UNITY", isFollowUp: false, hasActiveTask: false)));
    }

    [Fact]
    public void ShouldUseSemanticMemory_UsesFollowUpAndActiveTaskSignals()
    {
        Assert.True(AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
            "Сделай иначе", "CHAT", isFollowUp: true, hasActiveTask: false));
        Assert.True(AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
            "Продолжи проверку", "CHAT", isFollowUp: false, hasActiveTask: true));
    }

    [Fact]
    public void BackfillThrottle_AllowsOnlyOneRunPerInterval()
    {
        AsterPerformanceIntelligenceService.ResetBackfillThrottleForTests();
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(AsterPerformanceIntelligenceService.TryBeginEmbeddingBackfill(nowUtc: now));
        Assert.False(AsterPerformanceIntelligenceService.TryBeginEmbeddingBackfill(nowUtc: now.AddMinutes(9)));
        Assert.True(AsterPerformanceIntelligenceService.TryBeginEmbeddingBackfill(nowUtc: now.AddMinutes(10)));
    }

    [Fact]
    public async Task MemorySearchQueriesOnlyActiveRowsAndCategoryLookupIsBounded()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-memory-perf-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();

            await AsterMemoryService.UpsertCuratedAsync(
                database, "Адаптивные правила", "Пользователь предпочитает короткие ответы.",
                "Я предпочитаю короткие ответы.", "CHAT", 0.9, supersedesId: null);
            await AsterMemoryService.UpsertCuratedAsync(
                database, "Проекты", "Пользователь работает над проектом ASTER.",
                "Я работаю над проектом ASTER.", "CHAT", 0.9, supersedesId: null);

            var first = await AsterMemoryService.GetByCategoryAsync(database, "Адаптивные правила", limit: 5);
            var firstId = Assert.Single(first).Id;

            await AsterMemoryService.UpsertCuratedAsync(
                database, "Адаптивные правила", "Пользователь предпочитает структурированные ответы.",
                "В дальнейшем предпочитаю структурированные ответы.", "CHAT", 0.9, supersedesId: firstId);

            var active = await AsterMemoryService.GetActiveAsync(database);
            Assert.Equal(2, active.Count);
            Assert.All(active, item => Assert.Equal("active", item.Status));

            var adaptive = await AsterMemoryService.GetByCategoryAsync(database, "Адаптивные правила", limit: 1);
            var selected = Assert.Single(adaptive);
            Assert.Equal("Пользователь предпочитает структурированные ответы.", selected.Fact);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(databasePath)) File.Delete(databasePath);
            if (File.Exists(databasePath + "-wal")) File.Delete(databasePath + "-wal");
            if (File.Exists(databasePath + "-shm")) File.Delete(databasePath + "-shm");
        }
    }
}
