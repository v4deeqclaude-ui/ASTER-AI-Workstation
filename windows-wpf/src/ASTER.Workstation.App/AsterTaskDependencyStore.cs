using ASTER.Workstation.Data.Database;
using Microsoft.Data.Sqlite;

namespace ASTER.Workstation.App;

/// <summary>
/// Persists the local dependency graph for task steps. The graph is stored in
/// the user's existing SQLite database and is scoped to one task.
/// </summary>
public static class AsterTaskDependencyStore
{
    public static async Task SaveDependenciesAsync(
        SqliteDatabase database,
        long taskId,
        IReadOnlyList<AsterTaskDependencyEdge> dependencies,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await EnsureSchemaAsync(connection, cancellationToken);

        var positions = new List<int>();
        var statuses = new Dictionary<int, string>();
        await using (var readSteps = connection.CreateCommand())
        {
            readSteps.CommandText = """
                SELECT Position, Status FROM AsterTaskSteps
                WHERE TaskId = $taskId ORDER BY Position;
                """;
            readSteps.Parameters.AddWithValue("$taskId", taskId);
            await using var reader = await readSteps.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                positions.Add(reader.GetInt32(0));
                statuses[reader.GetInt32(0)] = reader.GetString(1);
            }
        }

        if (positions.Count == 0)
            throw new InvalidOperationException("Нельзя сохранить зависимости: у задачи нет этапов.");

        var plan = AsterTaskDependencyPlanner.Evaluate(positions, dependencies, statuses);
        if (!plan.IsValid)
            throw new ArgumentException(string.Join(" ", plan.Errors), nameof(dependencies));

        using var transaction = connection.BeginTransaction();
        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM AsterTaskStepDependencies WHERE TaskId = $taskId;";
            delete.Parameters.AddWithValue("$taskId", taskId);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var markPlan = connection.CreateCommand())
        {
            markPlan.Transaction = transaction;
            markPlan.CommandText = """
                INSERT INTO AsterTaskDependencyPlans (TaskId, GraphVersion, UpdatedUtc)
                VALUES ($taskId, 1, $now)
                ON CONFLICT(TaskId) DO UPDATE SET GraphVersion = excluded.GraphVersion, UpdatedUtc = excluded.UpdatedUtc;
                """;
            markPlan.Parameters.AddWithValue("$taskId", taskId);
            markPlan.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await markPlan.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var edge in dependencies ?? Array.Empty<AsterTaskDependencyEdge>())
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO AsterTaskStepDependencies (TaskId, StepPosition, DependsOnPosition)
                VALUES ($taskId, $step, $prerequisite);
                """;
            insert.Parameters.AddWithValue("$taskId", taskId);
            insert.Parameters.AddWithValue("$step", edge.StepPosition);
            insert.Parameters.AddWithValue("$prerequisite", edge.DependsOnPosition);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        transaction.Commit();
    }

    public static async Task<AsterTaskDependencyPlan> GetPlanAsync(
        SqliteDatabase database,
        long taskId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await EnsureSchemaAsync(connection, cancellationToken);

        var positions = new List<int>();
        var statuses = new Dictionary<int, string>();
        await using (var readSteps = connection.CreateCommand())
        {
            readSteps.CommandText = """
                SELECT Position, Status FROM AsterTaskSteps
                WHERE TaskId = $taskId ORDER BY Position;
                """;
            readSteps.Parameters.AddWithValue("$taskId", taskId);
            await using var reader = await readSteps.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                positions.Add(reader.GetInt32(0));
                statuses[reader.GetInt32(0)] = reader.GetString(1);
            }
        }

        var hasExplicitGraph = false;
        await using (var readPlan = connection.CreateCommand())
        {
            readPlan.CommandText = "SELECT 1 FROM AsterTaskDependencyPlans WHERE TaskId = $taskId;";
            readPlan.Parameters.AddWithValue("$taskId", taskId);
            hasExplicitGraph = await readPlan.ExecuteScalarAsync(cancellationToken) is not null;
        }

        var edges = new List<AsterTaskDependencyEdge>();
        await using (var readEdges = connection.CreateCommand())
        {
            readEdges.CommandText = """
                SELECT StepPosition, DependsOnPosition
                FROM AsterTaskStepDependencies
                WHERE TaskId = $taskId
                ORDER BY StepPosition, DependsOnPosition;
                """;
            readEdges.Parameters.AddWithValue("$taskId", taskId);
            await using var reader = await readEdges.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                edges.Add(new AsterTaskDependencyEdge(reader.GetInt32(0), reader.GetInt32(1)));
        }

        if (!hasExplicitGraph && positions.Count > 1)
        {
            for (var position = 2; position <= positions.Count; position++)
                edges.Add(new AsterTaskDependencyEdge(position, position - 1));
        }

        return AsterTaskDependencyPlanner.Evaluate(positions, edges, statuses);
    }

    public static async Task<bool> IsStepReadyAsync(
        SqliteDatabase database,
        long taskId,
        int stepPosition,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetPlanAsync(database, taskId, cancellationToken);
        return plan.IsValid && plan.ReadyPositions.Contains(stepPosition);
    }

    public static async Task<bool> CanMarkStepCompletedAsync(
        SqliteDatabase database,
        long taskId,
        int stepPosition,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetPlanAsync(database, taskId, cancellationToken);
        if (!plan.IsValid || !plan.EffectiveStatuses.TryGetValue(stepPosition, out var status))
            return false;
        return status is "Ready" or "InProgress" or "AwaitingVerification" or "Completed";
    }

    public static async Task<int?> GetNextReadyStepAsync(
        SqliteDatabase database,
        long taskId,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetPlanAsync(database, taskId, cancellationToken);
        if (!plan.IsValid) return null;
        return plan.ReadyPositions.Count > 0 ? plan.ReadyPositions[0] : null;
    }

    public static async Task<string> BuildContextAsync(
        SqliteDatabase database,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        var task = await AsterTaskExecutionService.GetLatestActiveAsync(database, workspace, cancellationToken);
        if (task is null || task.StepCount == 0) return string.Empty;

        var plan = await GetPlanAsync(database, task.Id, cancellationToken);
        if (!plan.IsValid)
            return "ГРАФ ЗАВИСИМОСТЕЙ НЕКОРРЕКТЕН. Не запускай инструменты для этой задачи. Причина: " +
                string.Join(" ", plan.Errors);

        var lines = new List<string>
        {
            "КОНТРОЛЬ ЗАВИСИМОСТЕЙ ЭТАПОВ (локальный граф):"
        };
        lines.Add(plan.ReadyPositions.Count == 0
            ? "Сейчас нет этапов, готовых к запуску."
            : "Готовы к выполнению: " + string.Join(", ", plan.ReadyPositions));
        foreach (var position in plan.BlockedPositions)
        {
            var unmet = await GetUnmetPrerequisitesAsync(database, task.Id, position, cancellationToken);
            lines.Add($"Этап {position} заблокирован до завершения этапов: {string.Join(", ", unmet)}.");
        }
        lines.Add("Не запускай этап, если его статус не Ready. Ответ инструмента сам по себе не доказывает завершение этапа.");
        return string.Join(Environment.NewLine, lines);
    }

    private static async Task<IReadOnlyList<int>> GetUnmetPrerequisitesAsync(
        SqliteDatabase database,
        long taskId,
        int position,
        CancellationToken cancellationToken)
    {
        var unmet = new List<int>();
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT d.DependsOnPosition
            FROM AsterTaskStepDependencies d
            LEFT JOIN AsterTaskSteps s
                ON s.TaskId = d.TaskId AND s.Position = d.DependsOnPosition
            WHERE d.TaskId = $taskId AND d.StepPosition = $position
                AND (s.Status IS NULL OR s.Status <> 'Completed')
            ORDER BY d.DependsOnPosition;
            """;
        command.Parameters.AddWithValue("$taskId", taskId);
        command.Parameters.AddWithValue("$position", position);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            unmet.Add(reader.GetInt32(0));
        return unmet;
    }

    private static async Task EnsureSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS AsterTaskDependencyPlans (
                TaskId INTEGER NOT NULL PRIMARY KEY,
                GraphVersion INTEGER NOT NULL DEFAULT 1,
                UpdatedUtc TEXT NOT NULL,
                FOREIGN KEY (TaskId) REFERENCES AsterTaskRuns(Id) ON DELETE CASCADE
            );
            CREATE TABLE IF NOT EXISTS AsterTaskStepDependencies (
                TaskId INTEGER NOT NULL,
                StepPosition INTEGER NOT NULL,
                DependsOnPosition INTEGER NOT NULL,
                PRIMARY KEY (TaskId, StepPosition, DependsOnPosition),
                CHECK (StepPosition <> DependsOnPosition),
                FOREIGN KEY (TaskId, StepPosition)
                    REFERENCES AsterTaskSteps(TaskId, Position) ON DELETE CASCADE,
                FOREIGN KEY (TaskId, DependsOnPosition)
                    REFERENCES AsterTaskSteps(TaskId, Position) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_AsterTaskStepDependencies_Prerequisite
                ON AsterTaskStepDependencies(TaskId, DependsOnPosition);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
