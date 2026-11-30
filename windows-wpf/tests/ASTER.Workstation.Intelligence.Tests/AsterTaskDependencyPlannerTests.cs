using System.IO;
using ASTER.Workstation.App;
using ASTER.Workstation.Data.Database;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterTaskDependencyPlannerTests
{
    [Fact]
    public void Evaluate_MarksIndependentStepsReadyAndDependentStepsBlocked()
    {
        var plan = AsterTaskDependencyPlanner.Evaluate(
            new[] { 1, 2, 3 },
            new[] { new AsterTaskDependencyEdge(2, 1) },
            new Dictionary<int, string> { [1] = "Pending", [2] = "Pending", [3] = "Pending" });

        Assert.True(plan.IsValid);
        Assert.Equal(new[] { 1, 3 }, plan.ReadyPositions);
        Assert.Equal(new[] { 2 }, plan.BlockedPositions);
        Assert.Equal("Blocked", plan.EffectiveStatuses[2]);
    }

    [Fact]
    public void Evaluate_ReleasesDependentStepOnlyAfterPrerequisiteIsCompleted()
    {
        var plan = AsterTaskDependencyPlanner.Evaluate(
            new[] { 1, 2 },
            new[] { new AsterTaskDependencyEdge(2, 1) },
            new Dictionary<int, string> { [1] = "Completed", [2] = "Pending" });

        Assert.True(plan.IsValid);
        Assert.Equal(new[] { 2 }, plan.ReadyPositions);
        Assert.Empty(plan.BlockedPositions);
    }

    [Fact]
    public void Evaluate_DoesNotTreatSkippedPrerequisiteAsCompleted()
    {
        var plan = AsterTaskDependencyPlanner.Evaluate(
            new[] { 1, 2 },
            new[] { new AsterTaskDependencyEdge(2, 1) },
            new Dictionary<int, string> { [1] = "Skipped", [2] = "Pending" });

        Assert.Equal(new[] { 2 }, plan.BlockedPositions);
        Assert.Empty(plan.ReadyPositions);
    }

    [Fact]
    public void Evaluate_DetectsCycle()
    {
        var plan = AsterTaskDependencyPlanner.Evaluate(
            new[] { 1, 2, 3 },
            new[]
            {
                new AsterTaskDependencyEdge(2, 1),
                new AsterTaskDependencyEdge(3, 2),
                new AsterTaskDependencyEdge(1, 3)
            });

        Assert.False(plan.IsValid);
        Assert.Contains(plan.Errors, error => error.Contains("цикличес", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 9)]
    [InlineData(1, 1)]
    public void Evaluate_RejectsInvalidEdges(int step, int prerequisite)
    {
        var plan = AsterTaskDependencyPlanner.Evaluate(
            new[] { 1, 2 },
            new[] { new AsterTaskDependencyEdge(step, prerequisite) });

        Assert.False(plan.IsValid);
        Assert.NotEmpty(plan.Errors);
    }

    [Fact]
    public void Evaluate_RejectsDuplicateEdgesAndStepPositions()
    {
        var duplicateEdge = AsterTaskDependencyPlanner.Evaluate(
            new[] { 1, 2 },
            new[] { new AsterTaskDependencyEdge(2, 1), new AsterTaskDependencyEdge(2, 1) });
        var duplicateStep = AsterTaskDependencyPlanner.Evaluate(
            new[] { 1, 1 },
            Array.Empty<AsterTaskDependencyEdge>());

        Assert.False(duplicateEdge.IsValid);
        Assert.False(duplicateStep.IsValid);
    }

    [Fact]
    public void ExtractDependencies_RecognizesIndependentAndDependentSteps()
    {
        const string answer = """
            1. Изучить проект [зависит от: нет]
            2. Проверить исходный код [зависит от: 1]
            3. Изучить документацию [зависит от: нет]
            4. Исправить ошибки [зависит от: 2]
            """;
        var steps = AsterTaskExecutionService.ExtractPlanSteps(answer, "Проверить проект");
        var edges = AsterTaskDependencyPlanner.ExtractDependencies(answer, steps);

        Assert.Equal(4, steps.Count);
        Assert.Equal(2, edges.Count);
        Assert.Contains(new AsterTaskDependencyEdge(2, 1), edges);
        Assert.Contains(new AsterTaskDependencyEdge(4, 2), edges);
    }

    [Fact]
    public void ExtractDependencies_UsesSequentialFallbackWhenModelOmitsMetadata()
    {
        var edges = AsterTaskDependencyPlanner.ExtractDependencies(
            "1. Изучить проект\n2. Проверить проект\n3. Собрать приложение",
            new[] { "Изучить проект", "Проверить проект", "Собрать приложение" });

        Assert.Equal(new[]
        {
            new AsterTaskDependencyEdge(2, 1),
            new AsterTaskDependencyEdge(3, 2)
        }, edges);
    }

    [Fact]
    public async Task Store_PersistsGraphAndRecalculatesReadyStepsAfterRestart()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-dependencies-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь проект и собери приложение.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId, new[] { "Изучить проект", "Исправить ошибки", "Изучить документацию" });
            await AsterTaskDependencyStore.SaveDependenciesAsync(
                database, taskId,
                new[] { new AsterTaskDependencyEdge(2, 1) });

            var initial = await AsterTaskDependencyStore.GetPlanAsync(database, taskId);
            Assert.Equal(new[] { 1, 3 }, initial.ReadyPositions);
            Assert.Equal(new[] { 2 }, initial.BlockedPositions);
            Assert.Equal(1, await AsterTaskDependencyStore.GetNextReadyStepAsync(database, taskId));

            await AsterTaskExecutionService.UpdateStepStatusAsync(database, taskId, 1, "Completed", "Проект изучен.");
            var reopenedDatabase = new SqliteDatabase(databasePath, pooling: false);
            var restored = await AsterTaskDependencyStore.GetPlanAsync(reopenedDatabase, taskId);

            Assert.Equal(new[] { 2, 3 }, restored.ReadyPositions);
            Assert.Empty(restored.BlockedPositions);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task Store_RejectsCyclicGraphWithoutReplacingExistingDependencies()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-dependencies-cycle-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь проект.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId, new[] { "Первый этап проверки", "Второй этап проверки" });
            var valid = new[] { new AsterTaskDependencyEdge(2, 1) };
            await AsterTaskDependencyStore.SaveDependenciesAsync(database, taskId, valid);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                AsterTaskDependencyStore.SaveDependenciesAsync(
                    database, taskId,
                    new[] { new AsterTaskDependencyEdge(2, 1), new AsterTaskDependencyEdge(1, 2) }));

            var restored = await AsterTaskDependencyStore.GetPlanAsync(database, taskId);
            Assert.True(restored.IsValid);
            Assert.Equal(new[] { 1 }, restored.ReadyPositions);
            Assert.Equal(new[] { 2 }, restored.BlockedPositions);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task Store_KeepsGraphsIsolatedBetweenTasks()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-dependencies-isolation-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var first = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Первая задача.");
            var second = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Вторая задача.");
            await AsterTaskExecutionService.SavePlanAsync(database, first, new[] { "Первый этап задачи A", "Второй этап задачи A" });
            await AsterTaskExecutionService.SavePlanAsync(database, second, new[] { "Первый этап задачи B", "Второй этап задачи B" });
            await AsterTaskDependencyStore.SaveDependenciesAsync(
                database, first, new[] { new AsterTaskDependencyEdge(2, 1) });
            await AsterTaskDependencyStore.SaveDependenciesAsync(
                database, second, Array.Empty<AsterTaskDependencyEdge>());

            var firstPlan = await AsterTaskDependencyStore.GetPlanAsync(database, first);
            var secondPlan = await AsterTaskDependencyStore.GetPlanAsync(database, second);

            Assert.Equal(new[] { 1 }, firstPlan.ReadyPositions);
            Assert.Equal(new[] { 1, 2 }, secondPlan.ReadyPositions);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task Store_LegacyPlanWithoutGraphUsesConservativeSequentialDependencies()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-dependencies-legacy-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Старая задача.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId, new[] { "Первый этап задачи", "Второй этап задачи" });

            var plan = await AsterTaskDependencyStore.GetPlanAsync(database, taskId);

            Assert.Equal(new[] { 1 }, plan.ReadyPositions);
            Assert.Equal(new[] { 2 }, plan.BlockedPositions);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task ExecutionLedger_RefusesPrematureCompletionAndVerification()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-dependencies-gate-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь два этапа последовательно.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId, new[] { "Сначала проверить исходные данные", "Затем применить изменение" });
            await AsterTaskDependencyStore.SaveDependenciesAsync(
                database, taskId, new[] { new AsterTaskDependencyEdge(2, 1) });

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                AsterTaskExecutionService.UpdateStepStatusAsync(database, taskId, 2, "Completed", "Попытка преждевременного завершения."));

            await AsterTaskExecutionService.RecordActionAsync(
                database, taskId,
                new AsterTaskActionEvent("tool.write_change", "VERIFIED", "Инструмент сообщил об успехе.", StepPosition: 2));

            var details = await AsterTaskExecutionService.GetLatestActiveDetailsAsync(database, "CHAT");
            Assert.NotNull(details);
            var action = Assert.Single(details!.Actions);
            Assert.Equal("RESPONSE_RECEIVED", action.Status);
            Assert.Equal("AwaitingVerification", details.Steps[1].Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                AsterTaskExecutionService.VerifyActionAsync(
                    database, taskId, action.Id, "Попытка подтвердить этап раньше зависимости."));
            Assert.False(await AsterTaskExecutionService.TryCompleteTaskAsync(database, taskId));
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task TaskStep_CanPersistFailedStateWithoutCompletingTheTask()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-dependencies-failed-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь проект.");
            await AsterTaskExecutionService.SavePlanAsync(database, taskId, new[] { "Проверить проект" });

            await AsterTaskExecutionService.UpdateStepStatusAsync(
                database, taskId, 1, "Failed", "Проверка завершилась ошибкой.");

            var snapshot = await AsterTaskExecutionService.GetLatestActiveAsync(database, "CHAT");
            Assert.NotNull(snapshot);
            Assert.Equal("Failed", snapshot!.Status);
            Assert.False(await AsterTaskExecutionService.TryCompleteTaskAsync(database, taskId));
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    private static void DeleteDatabaseFiles(string databasePath)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = databasePath + suffix;
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
