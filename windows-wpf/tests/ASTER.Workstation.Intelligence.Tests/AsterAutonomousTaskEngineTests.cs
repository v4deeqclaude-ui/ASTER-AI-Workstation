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
