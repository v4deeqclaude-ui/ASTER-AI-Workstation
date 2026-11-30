using System.IO;
using ASTER.Workstation.App;
using ASTER.Workstation.Data.Database;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterPerformanceIntelligenceTests
{
    [Theory]
    [InlineData("CHAT", "Привет!", false)]
    [InlineData("CHAT", "Спасибо большое.", false)]
    [InlineData("CHAT", "Да", false)]
    [InlineData("CHAT", "Что мы решили по проекту?", true)]
    [InlineData("CHAT", "Как меня зовут?", true)]
    [InlineData("CHAT", "Кто я?", true)]
    [InlineData("UNITY", "Проанализируй сцену Unity", true)]
    [InlineData("MUSIC", "Создай MIDI", true)]
    [InlineData("CHAT", "Создай MIDI", false)]
    public void ShouldUseSemanticMemory_RoutesSimpleAndContextualRequests(
        string workspace, string message, bool expected)
    {
        Assert.Equal(expected, AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
            message, workspace, isFollowUp: false, hasActiveTask: false));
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
    public void ShouldUseSemanticMemory_SkipsEmbeddingForOrdinaryLongChatMessages()
    {
        Assert.False(AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
            "Помоги мне составить список идей для следующего обновления приложения.",
            "CHAT",
            isFollowUp: false,
            hasActiveTask: false));

        Assert.True(AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
            "Напомни, что мы решили по архитектуре.",
            "CHAT",
            isFollowUp: false,
            hasActiveTask: false));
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
    public async Task CaptureFromUserMessageAsync_PersistsDurableFactWithoutBlockingOnEmbedding()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-memory-capture-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            using var cancellation = new CancellationTokenSource();

            await AsterMemoryService.CaptureFromUserMessageAsync(
                database,
                "CHAT",
                "Запомни: я работаю над проектом ASTER.",
                cancellationToken: cancellation.Token);

            var entry = Assert.Single(await AsterMemoryService.GetActiveAsync(database));
            Assert.Contains("проектом ASTER", entry.Fact, StringComparison.OrdinalIgnoreCase);
            Assert.Null(entry.EmbeddingJson);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(databasePath)) File.Delete(databasePath);
            if (File.Exists(databasePath + "-wal")) File.Delete(databasePath + "-wal");
            if (File.Exists(databasePath + "-shm")) File.Delete(databasePath + "-shm");
        }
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

    [Fact]
    public async Task InitializeAsync_AddsSearchIndexesAfterLegacyMemoryColumnsAreMigrated()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-memory-legacy-{Guid.NewGuid():N}.db");
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE AsterMemories (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Category TEXT NOT NULL,
                        Fact TEXT NOT NULL,
                        NormalizedFact TEXT NOT NULL UNIQUE,
                        SourceWorkspace TEXT NOT NULL DEFAULT 'CHAT',
                        Confidence REAL NOT NULL DEFAULT 0.75,
                        CreatedUtc TEXT NOT NULL,
                        UpdatedUtc TEXT NOT NULL,
                        LastUsedUtc TEXT NULL,
                        UseCount INTEGER NOT NULL DEFAULT 0
                    );
                    INSERT INTO AsterMemories
                        (Category, Fact, NormalizedFact, CreatedUtc, UpdatedUtc)
                    VALUES
                        ('Проекты', 'Legacy memory row', 'legacy memory row',
                         '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                    """;
                await command.ExecuteNonQueryAsync();
            }

            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();

            var active = await AsterMemoryService.GetActiveAsync(database);
            var entry = Assert.Single(active);
            Assert.Equal("Legacy memory row", entry.Fact);
            Assert.Equal("active", entry.Status);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(databasePath)) File.Delete(databasePath);
            if (File.Exists(databasePath + "-wal")) File.Delete(databasePath + "-wal");
            if (File.Exists(databasePath + "-shm")) File.Delete(databasePath + "-shm");
        }
    }


    [Theory]
    [InlineData("Привет!", false)]
    [InlineData("Спасибо!", false)]
    [InlineData("Спасибо большое.", false)]
    [InlineData("Да", false)]
    [InlineData("Напомни, что мы решили", true)]
    [InlineData("Спасибо, напомни, что мы решили", true)]
    public void ShouldSearchMemory_SkipsOnlySimpleSocialReplies(string message, bool expected)
    {
        Assert.Equal(expected, AsterPerformanceIntelligenceService.ShouldSearchMemory(message));
    }

}
