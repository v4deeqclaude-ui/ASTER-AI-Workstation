using System.IO;
using ASTER.Workstation.App;
using ASTER.Workstation.Data.Database;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterAutonomousTaskEngineTests
{
    [Fact]
    public async Task TaskCheckpoint_CanResumeAndCompleteOnlyAfterVerification()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();

            var taskId = await AsterTaskExecutionService.StartAsync(
                database, "UNITY", "Проверь сцену Unity и сохрани результат.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId,
                new[] { "Проверить активную сцену Unity", "Сохранить проверенный результат" });
            // These checkpoints are independent in this scenario; the action
            // verification, rather than a sequential dependency, blocks completion.
            await AsterTaskDependencyStore.SaveDependenciesAsync(
                database, taskId, Array.Empty<AsterTaskDependencyEdge>());

            var latest = await AsterTaskExecutionService.GetLatestActiveAsync(database, "UNITY");
            Assert.NotNull(latest);
            Assert.Equal("PlanReady", latest!.Status);
            Assert.Equal(2, latest.StepCount);

            await AsterTaskExecutionService.RecordActionAsync(
                database, taskId,
                new AsterTaskActionEvent("unity.get_active_scene", "RESPONSE_RECEIVED", "Активная сцена SampleScene обнаружена."));

            var details = await AsterTaskExecutionService.GetLatestActiveDetailsAsync(database, "UNITY");
            Assert.NotNull(details);
            Assert.Equal("AwaitingVerification", details!.Steps[0].Status);
            Assert.Equal("Pending", details.Steps[1].Status);
            var action = Assert.Single(details.Actions);
            Assert.True(action.Id > 0);
            Assert.Equal(1, action.StepPosition.GetValueOrDefault());

            var resumeContext = await AsterTaskExecutionService.BuildResumeContextAsync(database, "UNITY");
            Assert.Contains("SampleScene", resumeContext);
            Assert.Contains("не повторяй", resumeContext, StringComparison.OrdinalIgnoreCase);
            Assert.False(await AsterTaskExecutionService.TryCompleteTaskAsync(database, taskId));

            await AsterTaskExecutionService.UpdateStepStatusAsync(
                database, taskId, 2, "Completed", "Второй этап проверен.");
            Assert.False(await AsterTaskExecutionService.TryCompleteTaskAsync(database, taskId));

            await AsterTaskExecutionService.VerifyActionAsync(
                database, taskId, action.Id, "Пользователь подтвердил результат независимой проверки.");

            Assert.Null(await AsterTaskExecutionService.GetLatestActiveAsync(database, "UNITY"));
            var completed = await AsterTaskExecutionService.GetLatestAsync(database, "UNITY");
            Assert.NotNull(completed);
            Assert.Equal("Completed", completed!.Status);
            Assert.Contains("выполнена и проверена", AsterTaskExecutionService.FormatProgress(completed));
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task ConfirmCompletionByUser_ClosesOnlyUnblockedTasks()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-confirm-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь и сохрани проект.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId, new[] { "Проверить проект", "Сохранить результат" });
            await AsterTaskExecutionService.RecordActionAsync(
                database, taskId,
                new AsterTaskActionEvent("project.read_status", "RESPONSE_RECEIVED", "Проект доступен."));

            var completed = await AsterTaskExecutionService.ConfirmCompletionByUserAsync(
                database, taskId, "Пользователь подтвердил завершение задачи.");

            Assert.True(completed);
            Assert.Null(await AsterTaskExecutionService.GetLatestActiveAsync(database, "CHAT"));
            var snapshot = await AsterTaskExecutionService.GetLatestAsync(database, "CHAT");
            Assert.NotNull(snapshot);
            Assert.Equal("Completed", snapshot!.Status);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task ConfirmCompletionByUser_RefusesFailedOrApprovalPendingTasks()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-blocked-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var failedTask = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь проект.");
            await AsterTaskExecutionService.SavePlanAsync(database, failedTask, new[] { "Проверить проект" });
            await AsterTaskExecutionService.RecordActionAsync(
                database, failedTask,
                new AsterTaskActionEvent("project.inspect", "FAILED", "Инструмент вернул ошибку."));

            Assert.False(await AsterTaskExecutionService.ConfirmCompletionByUserAsync(
                database, failedTask, "Пользователь подтвердил завершение задачи."));
            var failedSnapshot = await AsterTaskExecutionService.GetLatestActiveAsync(database, "CHAT");
            Assert.NotNull(failedSnapshot);
            Assert.Equal("Blocked", failedSnapshot!.Status);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task ResumeTaskAsync_DoesNotClearBlockedOrFailedStates()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-resume-state-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();

            var blockedTask = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь проект.");
            await AsterTaskExecutionService.SavePlanAsync(database, blockedTask, new[] { "Проверить проект" });
            await AsterTaskExecutionService.RecordActionAsync(
                database, blockedTask,
                new AsterTaskActionEvent("project.inspect", "FAILED", "Инструмент завершился ошибкой."));
            await AsterTaskExecutionService.ResumeTaskAsync(database, blockedTask);
            var blocked = await AsterTaskExecutionService.GetLatestActiveAsync(database, "CHAT");
            Assert.NotNull(blocked);
            Assert.Equal("Blocked", blocked!.Status);

            var failedTask = await AsterTaskExecutionService.StartAsync(database, "MUSIC", "Выполни отдельную проверку.");
            await AsterTaskExecutionService.MarkFailedAsync(database, failedTask, "Требуется ручное вмешательство.");
            await AsterTaskExecutionService.ResumeTaskAsync(database, failedTask);
            var failed = await AsterTaskExecutionService.GetLatestActiveAsync(database, "MUSIC");
            Assert.NotNull(failed);
            Assert.Equal("Failed", failed!.Status);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task UpdateStepStatusAsync_NormalizesCaseAndKeepsTaskAndStepConsistent()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-status-case-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь проект.");
            await AsterTaskExecutionService.SavePlanAsync(database, taskId, new[] { "Проверить проект" });

            await AsterTaskExecutionService.UpdateStepStatusAsync(database, taskId, 1, "blocked", "Инструмент недоступен.");

            var snapshot = await AsterTaskExecutionService.GetLatestActiveAsync(database, "CHAT");
            Assert.NotNull(snapshot);
            Assert.Equal("Blocked", snapshot!.Status);
            var details = await AsterTaskExecutionService.GetLatestActiveDetailsAsync(database, "CHAT");
            Assert.NotNull(details);
            Assert.Equal("Blocked", Assert.Single(details!.Steps).Status);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task TryCompleteTaskAsync_DoesNotConvertFailedTaskToCompleted()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-failed-completion-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Выполни проверку.");
            await AsterTaskExecutionService.MarkFailedAsync(database, taskId, "Не удалось выполнить проверку.");

            Assert.False(await AsterTaskExecutionService.TryCompleteTaskAsync(database, taskId));
            var snapshot = await AsterTaskExecutionService.GetLatestAsync(database, "CHAT");
            Assert.NotNull(snapshot);
            Assert.Equal("Failed", snapshot!.Status);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Theory]
    [InlineData("Задача выполнена", true)]
    [InlineData("Подтверждаю выполнение", true)]
    [InlineData("Все этапы проверены", true)]
    [InlineData("Готово", false)]
    [InlineData("Продолжай", false)]
    public void IsExplicitCompletionConfirmation_RequiresClearConfirmation(string message, bool expected)
    {
        Assert.Equal(expected, AsterTaskExecutionService.IsExplicitCompletionConfirmation(message));
    }

    [Fact]
    public async Task SavePlanAsync_PreservesCompletedStepsWhenPlanIsRefined()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-plan-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Проверь проект и исправь ошибки.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId, new[] { "Проверить проект", "Исправить ошибки" });
            await AsterTaskExecutionService.UpdateStepStatusAsync(
                database, taskId, 1, "Completed", "Проект проверен.");

            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId, new[] { "Проверить проект", "Повторно проверить исправления" });

            var details = await AsterTaskExecutionService.GetLatestActiveDetailsAsync(database, "CHAT");
            Assert.NotNull(details);
            Assert.Equal("Completed", details!.Steps[0].Status);
            Assert.Equal("Pending", details.Steps[1].Status);
            Assert.Equal("Повторно проверить исправления", details.Steps[1].Title);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public async Task ResumeTaskAsync_DoesNotBypassAwaitingApproval()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-approval-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath, pooling: false);
            await database.InitializeAsync();
            var taskId = await AsterTaskExecutionService.StartAsync(database, "CHAT", "Опубликуй отчёт в GitHub.");
            await AsterTaskExecutionService.SavePlanAsync(database, taskId, new[] { "Подготовить публикацию" });
            await AsterTaskExecutionService.RecordActionAsync(
                database, taskId, new AsterTaskActionEvent("github.publish", "NOT_EXECUTED", "Ожидается подтверждение."));

            await AsterTaskExecutionService.ResumeTaskAsync(database, taskId);

            var latest = await AsterTaskExecutionService.GetLatestActiveAsync(database, "CHAT");
            Assert.NotNull(latest);
            Assert.Equal("AwaitingApproval", latest!.Status);
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Theory]
    [InlineData("Продолжай", true)]
    [InlineData("Да, продолжим", true)]
    [InlineData("возобнови задачу", true)]
    [InlineData("повтори удаление", false)]
    [InlineData("создай новый проект", false)]
    public void IsExplicitResumeRequest_RecognizesOnlyResumePhrases(string message, bool expected)
    {
        Assert.Equal(expected, AsterTaskExecutionService.IsExplicitResumeRequest(message));
    }

    [Fact]
    public void IsSameTaskGoal_MatchesClarifiedVersionsOfTheSameTask()
    {
        Assert.True(AsterTaskExecutionService.IsSameTaskGoal(
            "Удали старые записи из локальной базы. Уточнение пользователя: все записи старше года.",
            "Удали старые записи из локальной базы."));
        Assert.False(AsterTaskExecutionService.IsSameTaskGoal(
            "Создай новую сцену Unity.",
            "Оплати заказ на 50 евро."));
    }

    [Theory]
    [InlineData("unity.list_scenes", true)]
    [InlineData("unity.get_gameobjects", true)]
    [InlineData("filesystem.read_file", true)]
    [InlineData("unity.create_object", false)]
    [InlineData("filesystem.delete_file", false)]
    [InlineData("mcp.execute_command", false)]
    [InlineData("search_and_delete", false)]
    [InlineData("", false)]
    public void RetryClassifier_AllowsOnlyReadOnlyToolNames(string toolName, bool expected)
    {
        Assert.Equal(expected, AsterTaskExecutionService.IsSafeToRetryReadOnlyTool(toolName));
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
