using System.Text.RegularExpressions;
using ASTER.Workstation.Data.Database;
using Microsoft.Data.Sqlite;

namespace ASTER.Workstation.App;

public sealed record AsterTaskActionEvent(string ToolName, string Status, string Summary);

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
            .Select(match => SanitizeStoredText(Regex.Replace(match.Groups[1].Value.Trim(), @"\s+", " "), 240))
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
        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM AsterTaskSteps WHERE TaskId = $taskId;";
            delete.Parameters.AddWithValue("$taskId", taskId);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        for (var index = 0; index < normalized.Length; index++)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO AsterTaskSteps (TaskId, Position, Title, Status, CreatedUtc, UpdatedUtc)
                VALUES ($taskId, $position, $title, 'Pending', $now, $now);
                """;
            insert.Parameters.AddWithValue("$taskId", taskId);
            insert.Parameters.AddWithValue("$position", index + 1);
            insert.Parameters.AddWithValue("$title", normalized[index]);
            insert.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await insert.ExecuteNonQueryAsync(cancellationToken);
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
        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO AsterTaskActions (TaskId, ToolName, Status, Summary, CreatedUtc)
                VALUES ($taskId, $tool, $status, $summary, $now);
                """;
            insert.Parameters.AddWithValue("$taskId", taskId);
            insert.Parameters.AddWithValue("$tool", Limit(action.ToolName, 160));
            insert.Parameters.AddWithValue("$status", Limit(action.Status, 40));
            insert.Parameters.AddWithValue("$summary", SanitizeStoredText(action.Summary, 500));
            insert.Parameters.AddWithValue("$now", now);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        var actionStatus = (action.Status ?? "").ToUpperInvariant();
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
        await using (var updateStep = connection.CreateCommand())
        {
            updateStep.Transaction = transaction;
            updateStep.CommandText = """
                UPDATE AsterTaskSteps
                SET Status = $stepStatus, Result = $result, UpdatedUtc = $now
                WHERE Id = (
                    SELECT Id FROM AsterTaskSteps
                    WHERE TaskId = $taskId AND Status NOT IN ('Completed', 'Skipped', 'Blocked')
                    ORDER BY Position LIMIT 1
                );
                """;
            updateStep.Parameters.AddWithValue("$taskId", taskId);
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
