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
            var database = new SqliteDatabase(databasePath);
            await database.InitializeAsync();

            var taskId = await AsterTaskExecutionService.StartAsync(
                database, "UNITY", "Проверь сцену Unity и сохрани результат.");
            await AsterTaskExecutionService.SavePlanAsync(
                database, taskId,
                new[] { "Проверить активную сцену Unity", "Сохранить проверенный результат" });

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
    public async Task SavePlanAsync_PreservesCompletedStepsWhenPlanIsRefined()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"aster-task-plan-{Guid.NewGuid():N}.db");
        try
        {
            var database = new SqliteDatabase(databasePath);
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
            var database = new SqliteDatabase(databasePath);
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
