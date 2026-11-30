using System.Text;
using System.Text.RegularExpressions;
using ASTER.Workstation.Data.Database;
using Microsoft.Data.Sqlite;

namespace ASTER.Workstation.App;

public sealed record AsterTaskActionEvent(
    string ToolName, string Status, string Summary, long Id = 0, int? StepPosition = null);

public sealed record AsterTaskSnapshot(
    long Id,
    string Goal,
    string Status,
    int StepCount,
    int ActionCount,
    DateTime UpdatedUtc);

public sealed record AsterTaskStepSnapshot(
    int Position,
    string Title,
    string Status,
    string? Result,
    DateTime UpdatedUtc);

public sealed record AsterTaskResumeSnapshot(
    AsterTaskSnapshot Task,
    IReadOnlyList<AsterTaskStepSnapshot> Steps,
    IReadOnlyList<AsterTaskActionEvent> Actions);

/// <summary>
/// Local task ledger for multi-step requests. It tracks plans and observed tool outcomes;
/// it never treats a tool response as proof that the requested real-world change succeeded.
/// </summary>
public static class AsterTaskExecutionService
{
    private static readonly Regex PlanLine = new(
        @"^\s*(?:\d+[.)]|[-*•])\s+(.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public static async Task<long> StartAsync(
        SqliteDatabase database,
        string workspace,
        string goal,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(goal))
            throw new ArgumentException("Цель задачи не может быть пустой.", nameof(goal));

        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AsterTaskRuns (Workspace, Goal, Status, CreatedUtc, UpdatedUtc)
            VALUES ($workspace, $goal, 'Planning', $now, $now);
            """;
        command.Parameters.AddWithValue("$workspace", string.IsNullOrWhiteSpace(workspace) ? "CHAT" : workspace);
        command.Parameters.AddWithValue("$goal", SanitizeStoredText(goal, 4000));
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);

        await using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid();";
        return (long)(await idCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
    }

    public static IReadOnlyList<string> ExtractPlanSteps(string answer, string goal)
    {
        var steps = PlanLine.Matches(answer ?? "")
            .Select(match => SanitizeStoredText(Regex.Replace(Regex.Replace(match.Groups[1].Value.Trim(), @"\s*(?:\[|\()\s*(?:зависит от|depends on)\s*[:=].*?(?:\]|\))\s*$", "", RegexOptions.IgnoreCase), @"\s+", " "), 240))
            .Where(value => value.Length is >= 8 and <= 240)
            .Where(value => !value.StartsWith("готово:", StringComparison.OrdinalIgnoreCase) &&
                !value.StartsWith("проверено:", StringComparison.OrdinalIgnoreCase) &&
                !value.StartsWith("осталось:", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();

        return steps.Length >= 2
            ? steps
            : new[] { "Выполнить и проверить цель: " + SanitizeStoredText(goal, 200) };
    }

    public static async Task SavePlanAsync(
        SqliteDatabase database,
        long taskId,
        IReadOnlyList<string> steps,
        CancellationToken cancellationToken = default)
    {
        var normalized = (steps ?? Array.Empty<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => SanitizeStoredText(x, 240))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();

        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();
        for (var index = 0; index < normalized.Length; index++)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO AsterTaskSteps (TaskId, Position, Title, Status, CreatedUtc, UpdatedUtc)
                VALUES ($taskId, $position, $title, 'Pending', $now, $now)
                ON CONFLICT(TaskId, Position) DO UPDATE SET
                    Title = excluded.Title,
                    Status = CASE WHEN AsterTaskSteps.Title = excluded.Title
                        THEN AsterTaskSteps.Status ELSE 'Pending' END,
                    Result = CASE WHEN AsterTaskSteps.Title = excluded.Title
                        THEN AsterTaskSteps.Result ELSE NULL END,
                    UpdatedUtc = excluded.UpdatedUtc;
                """;
            insert.Parameters.AddWithValue("$taskId", taskId);
            insert.Parameters.AddWithValue("$position", index + 1);
            insert.Parameters.AddWithValue("$title", normalized[index]);
            insert.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var skipRemoved = connection.CreateCommand())
        {
            skipRemoved.Transaction = transaction;
            skipRemoved.CommandText = """
                UPDATE AsterTaskSteps
                SET Status = 'Skipped', Result = 'Этап исключён из обновлённого плана.', UpdatedUtc = $now
                WHERE TaskId = $taskId AND $lastPosition > 0 AND Position > $lastPosition AND Status = 'Pending';
                """;
            skipRemoved.Parameters.AddWithValue("$taskId", taskId);
            skipRemoved.Parameters.AddWithValue("$lastPosition", normalized.Length);
            skipRemoved.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await skipRemoved.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE AsterTaskRuns
                SET Status = CASE WHEN Status = 'Planning' THEN 'PlanReady' ELSE Status END,
                    UpdatedUtc = $now
                WHERE Id = $taskId;
                """;
            update.Parameters.AddWithValue("$taskId", taskId);
            update.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
        transaction.Commit();
    }

    public static async Task RecordActionAsync(
        SqliteDatabase database,
        long taskId,
        AsterTaskActionEvent action,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();
        var now = DateTime.UtcNow.ToString("O");
        var actionStatus = (action.Status ?? "").ToUpperInvariant();
        var stepPosition = action.StepPosition;

        if (stepPosition is null)
        {
            await using var findStep = connection.CreateCommand();
            findStep.Transaction = transaction;
            findStep.CommandText = actionStatus is "VERIFIED" or "USER_VERIFIED"
                ? """
                    SELECT Position FROM AsterTaskSteps
                    WHERE TaskId = $taskId AND Status IN ('AwaitingVerification', 'Blocked')
                    ORDER BY Position LIMIT 1;
                    """
                : """
                    SELECT Position FROM AsterTaskSteps
                    WHERE TaskId = $taskId AND Status IN ('Pending', 'InProgress')
                    ORDER BY Position LIMIT 1;
                    """;
            findStep.Parameters.AddWithValue("$taskId", taskId);
            var positionValue = await findStep.ExecuteScalarAsync(cancellationToken);
            if (positionValue is null or DBNull && actionStatus is not ("FAILED" or "NOT_EXECUTED"))
            {
                findStep.CommandText = """
                    SELECT Position FROM AsterTaskSteps
                    WHERE TaskId = $taskId AND Status IN ('AwaitingVerification', 'AwaitingApproval', 'Blocked')
                    ORDER BY Position LIMIT 1;
                    """;
                positionValue = await findStep.ExecuteScalarAsync(cancellationToken);
            }
            if (positionValue is not null && positionValue is not DBNull)
                stepPosition = Convert.ToInt32(positionValue);
        }

        if (actionStatus is "VERIFIED" or "USER_VERIFIED" &&
            stepPosition is int dependencyPosition &&
            !await AsterTaskDependencyStore.CanMarkStepCompletedAsync(
                database, taskId, dependencyPosition, cancellationToken))
        {
            // The tool may already have returned, but an out-of-order result is not
            // allowed to complete this step or authorize downstream work.
            actionStatus = "RESPONSE_RECEIVED";
        }

        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO AsterTaskActions (TaskId, ToolName, Status, Summary, CreatedUtc, StepPosition)
                VALUES ($taskId, $tool, $status, $summary, $now, $stepPosition);
                """;
            insert.Parameters.AddWithValue("$taskId", taskId);
            insert.Parameters.AddWithValue("$tool", Limit(action.ToolName, 160));
            insert.Parameters.AddWithValue("$status", Limit(action.Status, 40));
            insert.Parameters.AddWithValue("$summary", SanitizeStoredText(action.Summary, 500));
            insert.Parameters.AddWithValue("$now", now);
            insert.Parameters.AddWithValue("$stepPosition", stepPosition is null ? DBNull.Value : stepPosition.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        var taskStatus = actionStatus switch
        {
            "NOT_EXECUTED" => "AwaitingApproval",
            "FAILED" => "Blocked",
            "VERIFIED" or "USER_VERIFIED" => "InProgress",
            _ => "AwaitingVerification"
        };
        var stepStatus = actionStatus switch
        {
            "NOT_EXECUTED" => "AwaitingApproval",
            "FAILED" => "Blocked",
            "VERIFIED" or "USER_VERIFIED" => "Completed",
            _ => "AwaitingVerification"
        };
        if (stepPosition is not null)
        {
            await using var updateStep = connection.CreateCommand();
            updateStep.Transaction = transaction;
            updateStep.CommandText = actionStatus is "VERIFIED" or "USER_VERIFIED"
                ? """
                    UPDATE AsterTaskSteps
                    SET Status = 'Completed', Result = $result, UpdatedUtc = $now
                    WHERE TaskId = $taskId AND Position = $stepPosition
                        AND Status NOT IN ('Completed', 'Skipped');
                    """
                : """
                    UPDATE AsterTaskSteps
                    SET Status = $stepStatus, Result = $result, UpdatedUtc = $now
                    WHERE TaskId = $taskId AND Position = $stepPosition
                        AND Status IN ('Pending', 'InProgress', 'AwaitingVerification', 'AwaitingApproval', 'Blocked');
                    """;
            updateStep.Parameters.AddWithValue("$taskId", taskId);
            updateStep.Parameters.AddWithValue("$stepPosition", stepPosition.Value);
            updateStep.Parameters.AddWithValue("$stepStatus", stepStatus);
            updateStep.Parameters.AddWithValue("$result", SanitizeStoredText(action.Summary, 500));
            updateStep.Parameters.AddWithValue("$now", now);
            await updateStep.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE AsterTaskRuns
                SET Status = CASE
                    WHEN Status = 'Blocked' THEN 'Blocked'
                    WHEN Status = 'AwaitingApproval' AND $status <> 'InProgress' THEN 'AwaitingApproval'
                    WHEN $status = 'Blocked' THEN 'Blocked'
                    WHEN $status = 'AwaitingApproval' THEN 'AwaitingApproval'
                    WHEN $status = 'InProgress' THEN 'InProgress'
                    ELSE 'AwaitingVerification'
                END,
                UpdatedUtc = $now
                WHERE Id = $taskId;
                """;
            update.Parameters.AddWithValue("$taskId", taskId);
            update.Parameters.AddWithValue("$status", taskStatus);
            update.Parameters.AddWithValue("$now", now);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
        transaction.Commit();

        if (actionStatus is "VERIFIED" or "USER_VERIFIED")
            await TryCompleteTaskAsync(database, taskId, cancellationToken);
    }

    public static async Task FinalizeResponseAsync(
        SqliteDatabase database,
        long taskId,
        bool requiresVerification,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AsterTaskRuns
            SET Status = CASE
                WHEN Status IN ('Blocked', 'AwaitingApproval') THEN Status
                WHEN $verify = 1 OR EXISTS (SELECT 1 FROM AsterTaskActions a WHERE a.TaskId = AsterTaskRuns.Id)
                    THEN 'AwaitingVerification'
                ELSE 'PlanReady'
            END,
            UpdatedUtc = $now
            WHERE Id = $taskId;
            """;
        command.Parameters.AddWithValue("$taskId", taskId);
        command.Parameters.AddWithValue("$verify", requiresVerification ? 1 : 0);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
        await TryCompleteTaskAsync(database, taskId, cancellationToken);
    }

    public static async Task MarkFailedAsync(
        SqliteDatabase database,
        long taskId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AsterTaskRuns
            SET Status = CASE WHEN Status IN ('AwaitingApproval', 'Blocked') THEN Status ELSE 'Failed' END,
                UpdatedUtc = $now
            WHERE Id = $taskId;
            """;
        command.Parameters.AddWithValue("$taskId", taskId);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
        WorkspaceActivityLog.Write("TASK_ENGINE", "Задача #" + taskId + " остановлена: " + Limit(reason, 300));
    }

    public static async Task<AsterTaskSnapshot?> GetLatestAsync(
        SqliteDatabase database,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.Id, r.Goal, r.Status, r.UpdatedUtc,
                   (SELECT COUNT(*) FROM AsterTaskSteps s WHERE s.TaskId = r.Id),
                   (SELECT COUNT(*) FROM AsterTaskActions a WHERE a.TaskId = r.Id)
            FROM AsterTaskRuns r
            WHERE r.Workspace = $workspace
            ORDER BY r.Id DESC LIMIT 1;
            """;
        command.Parameters.AddWithValue("$workspace", workspace);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new AsterTaskSnapshot(
            reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
            reader.GetInt32(4), reader.GetInt32(5),
            DateTime.TryParse(reader.GetString(3), out var updated) ? updated : DateTime.MinValue);
    }

    public static bool IsExplicitResumeRequest(string? message)
    {
        var normalized = Regex.Replace((message ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}\s]", " ");
        normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
        var markers = new[]
        {
            "продолжай", "продолжи", "продолжить", "продолжим",
            "возобнови", "возобновить", "да продолжай", "да продолжим",
            "continue", "resume"
        };
        return markers.Any(marker => normalized == marker ||
            normalized.StartsWith(marker + " ", StringComparison.Ordinal));
    }

    public static bool IsSameTaskGoal(string existingGoal, string candidateGoal)
    {
        var existing = NormalizeGoal(existingGoal);
        var candidate = NormalizeGoal(candidateGoal);
        if (existing.Length == 0 || candidate.Length == 0) return false;
        if (existing == candidate || existing.Contains(candidate, StringComparison.Ordinal) ||
            candidate.Contains(existing, StringComparison.Ordinal)) return true;

        var existingTokens = existing.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var candidateTokens = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var smallerCount = Math.Min(existingTokens.Count, candidateTokens.Count);
        if (smallerCount == 0) return false;
        var overlap = existingTokens.Intersect(candidateTokens, StringComparer.Ordinal).Count();
        return overlap / (double)smallerCount >= 0.7;
    }

    public static async Task ResumeTaskAsync(
        SqliteDatabase database,
        long taskId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AsterTaskRuns
            SET Status = CASE WHEN Status IN ('AwaitingApproval', 'AwaitingVerification', 'Blocked', 'Failed')
                THEN Status ELSE 'InProgress' END,
                UpdatedUtc = $now
            WHERE Id = $taskId AND Status NOT IN ('Completed', 'Cancelled', 'Blocked', 'Failed');
            """;
        command.Parameters.AddWithValue("$taskId", taskId);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string NormalizeGoal(string? value)
    {
        var normalized = Regex.Replace((value ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}\s]", " ");
        return Regex.Replace(normalized, @"\s+", " ").Trim();
    }

    public static async Task<AsterTaskSnapshot?> GetLatestActiveAsync(
        SqliteDatabase database,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.Id, r.Goal, r.Status, r.UpdatedUtc,
                   (SELECT COUNT(*) FROM AsterTaskSteps s WHERE s.TaskId = r.Id),
                   (SELECT COUNT(*) FROM AsterTaskActions a WHERE a.TaskId = r.Id)
            FROM AsterTaskRuns r
            WHERE r.Workspace = $workspace AND r.Status NOT IN ('Completed', 'Cancelled')
            ORDER BY r.Id DESC LIMIT 1;
            """;
        command.Parameters.AddWithValue("$workspace", workspace);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new AsterTaskSnapshot(
            reader.GetInt64(0), SanitizeStoredText(reader.GetString(1), 4000), reader.GetString(2),
            reader.GetInt32(4), reader.GetInt32(5),
            DateTime.TryParse(reader.GetString(3), out var updated) ? updated : DateTime.MinValue);
    }

    public static async Task<AsterTaskResumeSnapshot?> GetLatestActiveDetailsAsync(
        SqliteDatabase database,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        var task = await GetLatestActiveAsync(database, workspace, cancellationToken);
        if (task is null) return null;

        var steps = new List<AsterTaskStepSnapshot>();
        var actions = new List<AsterTaskActionEvent>();
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using (var stepCommand = connection.CreateCommand())
        {
            stepCommand.CommandText = """
                SELECT Position, Title, Status, Result, UpdatedUtc
                FROM AsterTaskSteps WHERE TaskId = $taskId ORDER BY Position;
                """;
            stepCommand.Parameters.AddWithValue("$taskId", task.Id);
            await using var reader = await stepCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                steps.Add(new AsterTaskStepSnapshot(
                    reader.GetInt32(0),
                    SanitizeStoredText(reader.GetString(1), 240),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : SanitizeStoredText(reader.GetString(3), 500),
                    DateTime.TryParse(reader.GetString(4), out var updated) ? updated : DateTime.MinValue));
            }
        }

        await using (var actionCommand = connection.CreateCommand())
        {
            actionCommand.CommandText = """
                SELECT Id, ToolName, Status, Summary, StepPosition
                FROM AsterTaskActions WHERE TaskId = $taskId
                ORDER BY Id DESC LIMIT 8;
                """;
            actionCommand.Parameters.AddWithValue("$taskId", task.Id);
            await using var reader = await actionCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                actions.Add(new AsterTaskActionEvent(
                    Limit(reader.GetString(1), 160),
                    Limit(reader.GetString(2), 40),
                    SanitizeStoredText(reader.GetString(3), 500),
                    reader.GetInt64(0),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4)));
        }
        actions.Reverse();
        return new AsterTaskResumeSnapshot(task, steps, actions);
    }

    public static async Task<string> BuildResumeContextAsync(
        SqliteDatabase database,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await GetLatestActiveDetailsAsync(database, workspace, cancellationToken);
        if (snapshot is null) return "";

        var output = new StringBuilder();
        output.AppendLine("АКТИВНАЯ ЗАДАЧА ИЗ ЛОКАЛЬНОГО ЖУРНАЛА ASTER:");
        output.AppendLine("Цель: " + SanitizeStoredText(snapshot.Task.Goal, 1200));
        output.AppendLine("Состояние: " + snapshot.Task.Status + ".");
        if (snapshot.Steps.Count > 0)
        {
            output.AppendLine("Контрольные этапы:");
            foreach (var step in snapshot.Steps.Take(5))
            {
                output.Append(step.Position).Append(". [").Append(step.Status).Append("] ")
                    .Append(step.Title);
                if (!string.IsNullOrWhiteSpace(step.Result))
                    output.Append(" — ").Append(step.Result);
                output.AppendLine();
            }
        }
        if (snapshot.Actions.Count > 0)
        {
            output.AppendLine("Последние действия инструментов:");
            foreach (var action in snapshot.Actions.TakeLast(6))
            {
                if (action.StepPosition is int position)
                    output.Append("Этап ").Append(position).Append(": ");
                output.Append("• ").Append(action.ToolName).Append(" [")
                    .Append(action.Status).Append("] ").AppendLine(action.Summary);
            }
        }

        output.AppendLine("Это контрольная точка, а не разрешение на повтор действий. Не повторяй запись, удаление, отправку, публикацию, установку или иные внешние действия автоматически.");
        output.AppendLine("Если задача ожидает проверки — сначала используй безопасную read-only проверку. Если она заблокирована или ожидает подтверждения — объясни причину и дождись решения пользователя. Не объявляй задачу завершённой без проверенного результата.");
        var result = output.ToString().Trim();
        return result.Length <= 5_000 ? result : result[..5_000] + "\n[Контекст задачи сокращён]";
    }

    public static async Task UpdateStepStatusAsync(
        SqliteDatabase database,
        long taskId,
        int position,
        string status,
        string? result = null,
        CancellationToken cancellationToken = default)
    {
        var allowed = new[]
        {
            "Pending", "InProgress", "AwaitingApproval", "AwaitingVerification",
            "Blocked", "Failed", "Completed", "Skipped"
        };
        var normalizedStatus = allowed.FirstOrDefault(value =>
            string.Equals(value, status, StringComparison.OrdinalIgnoreCase));
        if (normalizedStatus is null)
            throw new ArgumentException("Недопустимый статус этапа задачи.", nameof(status));
        if (normalizedStatus == "Completed" &&
            !await AsterTaskDependencyStore.CanMarkStepCompletedAsync(
                database, taskId, position, cancellationToken))
            throw new InvalidOperationException("Нельзя завершить этап до подтверждённого выполнения всех его зависимостей.");

        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE AsterTaskSteps
            SET Status = $status, Result = $result, UpdatedUtc = $now
            WHERE TaskId = $taskId AND Position = $position;
            """;
        command.Parameters.AddWithValue("$taskId", taskId);
        command.Parameters.AddWithValue("$position", position);
        command.Parameters.AddWithValue("$status", normalizedStatus);
        command.Parameters.AddWithValue("$result", string.IsNullOrWhiteSpace(result) ? DBNull.Value : SanitizeStoredText(result, 500));
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        var changed = await command.ExecuteNonQueryAsync(cancellationToken);
        if (changed == 0) throw new InvalidOperationException("Этап задачи не найден.");

        var taskStatus = normalizedStatus switch
        {
            "Blocked" => "Blocked",
            "AwaitingApproval" => "AwaitingApproval",
            "AwaitingVerification" => "AwaitingVerification",
            "Failed" => "Failed",
            "InProgress" => "InProgress",
            _ => "InProgress"
        };
        await using var updateTask = connection.CreateCommand();
        updateTask.Transaction = transaction;
        updateTask.CommandText = """
            UPDATE AsterTaskRuns
            SET Status = CASE
                WHEN Status = 'Blocked' AND $status <> 'InProgress' THEN 'Blocked'
                WHEN $status = 'Blocked' THEN 'Blocked'
                WHEN $status = 'AwaitingApproval' THEN 'AwaitingApproval'
                WHEN $status = 'AwaitingVerification' THEN 'AwaitingVerification'
                ELSE $status
            END,
            UpdatedUtc = $now
            WHERE Id = $taskId;
            """;
        updateTask.Parameters.AddWithValue("$taskId", taskId);
        updateTask.Parameters.AddWithValue("$status", taskStatus);
        updateTask.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await updateTask.ExecuteNonQueryAsync(cancellationToken);
        transaction.Commit();

        if (normalizedStatus is "Completed" or "Skipped")
            await TryCompleteTaskAsync(database, taskId, cancellationToken);
    }

    /// <summary>
    /// Marks a specific tool action as verified only after an independent read-only check
    /// or explicit user confirmation has established the result.
    /// </summary>
    public static async Task VerifyActionAsync(
        SqliteDatabase database,
        long taskId,
        long actionId,
        string verificationSummary,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();
        int? stepPosition = null;
        await using (var findAction = connection.CreateCommand())
        {
            findAction.Transaction = transaction;
            findAction.CommandText = """
                SELECT StepPosition FROM AsterTaskActions
                WHERE Id = $actionId AND TaskId = $taskId
                    AND Status IN ('RESPONSE_RECEIVED', 'UNVERIFIED');
                """;
            findAction.Parameters.AddWithValue("$taskId", taskId);
            findAction.Parameters.AddWithValue("$actionId", actionId);
            var positionValue = await findAction.ExecuteScalarAsync(cancellationToken);
            if (positionValue is not null && positionValue is not DBNull)
                stepPosition = Convert.ToInt32(positionValue);
        }

        if (stepPosition is int verifiedPosition &&
            !await AsterTaskDependencyStore.CanMarkStepCompletedAsync(
                database, taskId, verifiedPosition, cancellationToken))
            throw new InvalidOperationException("Нельзя подтвердить этап до завершения его обязательных зависимостей.");

        await using (var verify = connection.CreateCommand())
        {
            verify.Transaction = transaction;
            verify.CommandText = """
                UPDATE AsterTaskActions
                SET Status = 'USER_VERIFIED', Summary = $summary
                WHERE Id = $actionId AND TaskId = $taskId
                    AND Status IN ('RESPONSE_RECEIVED', 'UNVERIFIED');
                """;
            verify.Parameters.AddWithValue("$taskId", taskId);
            verify.Parameters.AddWithValue("$actionId", actionId);
            verify.Parameters.AddWithValue("$summary", SanitizeStoredText(verificationSummary, 500));
            var changed = await verify.ExecuteNonQueryAsync(cancellationToken);
            if (changed == 0)
                throw new InvalidOperationException("Действие не найдено или его нельзя подтвердить в текущем статусе.");
        }

        if (stepPosition is not null)
        {
            await using var step = connection.CreateCommand();
            step.Transaction = transaction;
            step.CommandText = """
                UPDATE AsterTaskSteps
                SET Status = 'Completed', Result = $summary, UpdatedUtc = $now
                WHERE TaskId = $taskId AND Position = $stepPosition
                    AND Status = 'AwaitingVerification';
                """;
            step.Parameters.AddWithValue("$taskId", taskId);
            step.Parameters.AddWithValue("$stepPosition", stepPosition.Value);
            step.Parameters.AddWithValue("$summary", SanitizeStoredText(verificationSummary, 500));
            step.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await step.ExecuteNonQueryAsync(cancellationToken);
        }
        transaction.Commit();
        await TryCompleteTaskAsync(database, taskId, cancellationToken);
    }

    public static async Task<bool> TryCompleteTaskAsync(
        SqliteDatabase database,
        long taskId,
        CancellationToken cancellationToken = default)
    {
        var dependencyPlan = await AsterTaskDependencyStore.GetPlanAsync(database, taskId, cancellationToken);
        if (!dependencyPlan.IsValid || dependencyPlan.BlockedPositions.Count > 0)
            return false;

        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var check = connection.CreateCommand();
        check.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM AsterTaskSteps
                    WHERE TaskId = $taskId AND Status NOT IN ('Completed', 'Skipped')),
                (SELECT COUNT(*) FROM AsterTaskActions
                    WHERE TaskId = $taskId AND Status NOT IN ('VERIFIED', 'USER_VERIFIED', 'SUPERSEDED'));
            """;
        check.Parameters.AddWithValue("$taskId", taskId);
        await using var reader = await check.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return false;
        var incompleteSteps = reader.GetInt32(0);
        var unverifiedActions = reader.GetInt32(1);
        await reader.DisposeAsync();
        if (incompleteSteps > 0 || unverifiedActions > 0) return false;

        await using var update = connection.CreateCommand();
        update.CommandText = """
            UPDATE AsterTaskRuns SET Status = 'Completed', UpdatedUtc = $now
            WHERE Id = $taskId AND Status NOT IN ('Blocked', 'Failed', 'AwaitingApproval', 'Cancelled');
            """;
        update.Parameters.AddWithValue("$taskId", taskId);
        update.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        var updated = await update.ExecuteNonQueryAsync(cancellationToken);
        return updated > 0;
    }

    public static bool IsExplicitCompletionConfirmation(string? message)
    {
        var normalized = Regex.Replace((message ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}\s]", " ");
        normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
        var confirmations = new[]
        {
            "задача выполнена", "задача завершена", "подтверждаю выполнение",
            "подтверждаю что задача выполнена", "подтверждаю что все выполнено",
            "все этапы выполнены", "все этапы проверены",
            "confirm task completion", "task completed", "all steps verified"
        };
        return confirmations.Any(item => normalized == item ||
            normalized.StartsWith(item + " ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Records explicit user confirmation as verification, but refuses to close a task
    /// that still contains failed, blocked, or approval-pending actions.
    /// </summary>
    public static async Task<bool> ConfirmCompletionByUserAsync(
        SqliteDatabase database,
        long taskId,
        string confirmationSummary,
        CancellationToken cancellationToken = default)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using (var check = connection.CreateCommand())
        {
            check.CommandText = """
                SELECT
                    (SELECT Status FROM AsterTaskRuns WHERE Id = $taskId),
                    (SELECT COUNT(*) FROM AsterTaskActions
                        WHERE TaskId = $taskId AND Status IN ('FAILED', 'NOT_EXECUTED')),
                    (SELECT COUNT(*) FROM AsterTaskSteps
                        WHERE TaskId = $taskId AND Status IN ('Blocked', 'AwaitingApproval'));
                """;
            check.Parameters.AddWithValue("$taskId", taskId);
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) return false;
            var status = reader.IsDBNull(0) ? "" : reader.GetString(0);
            if (status is "Blocked" or "Failed" or "AwaitingApproval" or "Cancelled" ||
                reader.GetInt32(1) > 0 || reader.GetInt32(2) > 0)
                return false;
        }

        using (var transaction = connection.BeginTransaction())
        {
            await using (var actions = connection.CreateCommand())
            {
                actions.Transaction = transaction;
                actions.CommandText = """
                    UPDATE AsterTaskActions
                    SET Status = 'USER_VERIFIED', Summary = $summary
                    WHERE TaskId = $taskId AND Status IN ('RESPONSE_RECEIVED', 'UNVERIFIED');
                    """;
                actions.Parameters.AddWithValue("$taskId", taskId);
                actions.Parameters.AddWithValue("$summary", SanitizeStoredText(confirmationSummary, 500));
                await actions.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var steps = connection.CreateCommand())
            {
                steps.Transaction = transaction;
                steps.CommandText = """
                    UPDATE AsterTaskSteps
                    SET Status = 'Completed', Result = $summary, UpdatedUtc = $now
                    WHERE TaskId = $taskId AND Status IN ('Pending', 'InProgress', 'AwaitingVerification');
                    """;
                steps.Parameters.AddWithValue("$taskId", taskId);
                steps.Parameters.AddWithValue("$summary", SanitizeStoredText(confirmationSummary, 500));
                steps.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
                await steps.ExecuteNonQueryAsync(cancellationToken);
            }
            transaction.Commit();
        }

        return await TryCompleteTaskAsync(database, taskId, cancellationToken);
    }

    public static bool IsSafeToRetryReadOnlyTool(string toolName)
    {
        var tokens = (toolName ?? "").Split(new[] { '_', '-', '.', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return false;
        var writeTokens = new[]
        {
            "create", "add", "insert", "update", "edit", "set", "delete", "remove",
            "write", "save", "send", "execute", "run", "start", "stop", "move",
            "upload", "publish", "deploy", "install", "commit", "push", "export"
        };
        if (writeTokens.Any(token => tokens.Any(part => string.Equals(part, token, StringComparison.OrdinalIgnoreCase))))
            return false;

        var readTokens = new[]
        {
            "get", "list", "read", "search", "find", "inspect", "check", "status",
            "describe", "query", "fetch", "show", "enumerate", "discover"
        };
        return readTokens.Any(token => tokens.Any(part => string.Equals(part, token, StringComparison.OrdinalIgnoreCase)));
    }

    public static string FormatProgress(AsterTaskSnapshot snapshot)
    {
        var state = snapshot.Status switch
        {
            "Planning" => "составляется план",
            "PlanReady" => "план подготовлен; выполнение ещё не подтверждено",
            "InProgress" => "выполняется; контрольные точки сохраняются",
            "Completed" => "выполнена и проверена",
            "AwaitingVerification" => "ожидает проверки фактического результата",
            "AwaitingApproval" => "ожидает разрешения пользователя",
            "Blocked" => "заблокирована ошибкой инструмента",
            "Failed" => "не выполнена",
            _ => snapshot.Status
        };
        return $"Задача #{snapshot.Id}: {state} · этапов: {snapshot.StepCount} · действий инструментов: {snapshot.ActionCount}";
    }

    public static string SanitizeStoredText(string? value, int maxLength = 500)
    {
        var safe = (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        var sensitiveMarkers = new[]
        {
            "парол", "api key", "api_key", "access token", "access_token",
            "refresh token", "refresh_token", "bearer ", "secret", "секрет",
            "приватный ключ", "private key", "credit card", "cvv", "iban",
            "номер карты", "код безопасности"
        };
        if (sensitiveMarkers.Any(marker => safe.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            return "[Текст скрыт: возможные чувствительные данные]";
        return safe.Length > maxLength ? safe[..maxLength] : safe;
    }

    private static string Limit(string? value, int maxLength)
    {
        var safe = (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        return safe.Length > maxLength ? safe[..maxLength] : safe;
    }
}
