using System.IO;
using ASTER.Workstation.Core.Services;
using Microsoft.Data.Sqlite;

namespace ASTER.Workstation.Data.Database;

public sealed class SqliteDatabase
{
    private readonly string? _databaseFile;
    private readonly bool _pooling;

    public SqliteDatabase(string? databaseFile = null, bool pooling = true)
    {
        _databaseFile = string.IsNullOrWhiteSpace(databaseFile) ? null : Path.GetFullPath(databaseFile);
        _pooling = pooling;
    }

    public SqliteConnection CreateConnection()
    {
        string databaseFile;
        if (_databaseFile is null)
        {
            AppPaths.EnsureCreated();
            databaseFile = AppPaths.DatabaseFile;
        }
        else
        {
            var directory = Path.GetDirectoryName(_databaseFile);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
            databaseFile = _databaseFile;
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = _pooling
        };
        return new SqliteConnection(builder.ToString());
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS Projects (
                    Id TEXT NOT NULL PRIMARY KEY,
                    Name TEXT NOT NULL,
                    RootPath TEXT NOT NULL UNIQUE,
                    AddedUtc TEXT NOT NULL,
                    LastOpenedUtc TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS AppSettings (
                    [Key] TEXT NOT NULL PRIMARY KEY,
                    [Value] TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS AsterMemories (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Category TEXT NOT NULL,
                    Fact TEXT NOT NULL,
                    NormalizedFact TEXT NOT NULL UNIQUE,
                    SourceWorkspace TEXT NOT NULL DEFAULT 'CHAT',
                    Confidence REAL NOT NULL DEFAULT 0.75,
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL,
                    LastUsedUtc TEXT NULL,
                    UseCount INTEGER NOT NULL DEFAULT 0,
                    EmbeddingJson TEXT NULL,
                    EmbeddingModel TEXT NULL,
                    SourceExcerpt TEXT NULL,
                    Status TEXT NOT NULL DEFAULT 'active',
                    SupersedesId INTEGER NULL
                );
                CREATE INDEX IF NOT EXISTS IX_AsterMemories_Category ON AsterMemories(Category);
                CREATE TABLE IF NOT EXISTS AiMessages (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Role TEXT NOT NULL,
                    Content TEXT NOT NULL,
                    CreatedUtc TEXT NOT NULL,
                    Workspace TEXT NOT NULL DEFAULT 'CHAT'
                );
                CREATE TABLE IF NOT EXISTS AsterTaskRuns (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Workspace TEXT NOT NULL DEFAULT 'CHAT',
                    Goal TEXT NOT NULL,
                    Status TEXT NOT NULL DEFAULT 'Planning',
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_AsterTaskRuns_Workspace_Id
                    ON AsterTaskRuns(Workspace, Id DESC);
                CREATE TABLE IF NOT EXISTS AsterTaskSteps (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    TaskId INTEGER NOT NULL,
                    Position INTEGER NOT NULL,
                    Title TEXT NOT NULL,
                    Status TEXT NOT NULL DEFAULT 'Pending',
                    Result TEXT NULL,
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL,
                    FOREIGN KEY(TaskId) REFERENCES AsterTaskRuns(Id) ON DELETE CASCADE,
                    UNIQUE(TaskId, Position)
                );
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
                CREATE TABLE IF NOT EXISTS AsterTaskActions (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    TaskId INTEGER NOT NULL,
                    ToolName TEXT NOT NULL,
                    Status TEXT NOT NULL,
                    Summary TEXT NOT NULL,
                    CreatedUtc TEXT NOT NULL,
                    StepPosition INTEGER NULL,
                    FOREIGN KEY(TaskId) REFERENCES AsterTaskRuns(Id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS IX_AsterTaskActions_TaskId
                    ON AsterTaskActions(TaskId, Id);
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var hasTaskActionStepPosition = false;
        await using (var inspectActions = connection.CreateCommand())
        {
            inspectActions.CommandText = "PRAGMA table_info(AsterTaskActions);";
            await using var reader = await inspectActions.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (string.Equals(reader.GetString(1), "StepPosition", StringComparison.OrdinalIgnoreCase))
                {
                    hasTaskActionStepPosition = true;
                    break;
                }
            }
        }

        if (!hasTaskActionStepPosition)
        {
            await using var migrateActions = connection.CreateCommand();
            migrateActions.CommandText = "ALTER TABLE AsterTaskActions ADD COLUMN StepPosition INTEGER NULL;";
            await migrateActions.ExecuteNonQueryAsync(cancellationToken);
        }

        var hasWorkspaceColumn = false;
        await using (var inspect = connection.CreateCommand())
        {
            inspect.CommandText = "PRAGMA table_info(AiMessages);";
            await using var reader = await inspect.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (string.Equals(reader.GetString(1), "Workspace", StringComparison.OrdinalIgnoreCase))
                {
                    hasWorkspaceColumn = true;
                    break;
                }
            }
        }

        if (!hasWorkspaceColumn)
        {
            await using var migrate = connection.CreateCommand();
            migrate.CommandText = "ALTER TABLE AiMessages ADD COLUMN Workspace TEXT NOT NULL DEFAULT 'CHAT';";
            await migrate.ExecuteNonQueryAsync(cancellationToken);
        }
        var memoryColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var inspectMemories = connection.CreateCommand())
        {
            inspectMemories.CommandText = "PRAGMA table_info(AsterMemories);";
            await using var reader = await inspectMemories.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                memoryColumns.Add(reader.GetString(1));
        }

        var curatedColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var inspectCurated = connection.CreateCommand())
        {
            inspectCurated.CommandText = "PRAGMA table_info(AsterMemories);";
            await using var reader = await inspectCurated.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                curatedColumns.Add(reader.GetString(1));
        }

        var curatedMigrations = new List<string>();
        if (!curatedColumns.Contains("SourceExcerpt"))
            curatedMigrations.Add("ALTER TABLE AsterMemories ADD COLUMN SourceExcerpt TEXT NULL;");
        if (!curatedColumns.Contains("Status"))
            curatedMigrations.Add("ALTER TABLE AsterMemories ADD COLUMN Status TEXT NOT NULL DEFAULT 'active';");
        if (!curatedColumns.Contains("SupersedesId"))
            curatedMigrations.Add("ALTER TABLE AsterMemories ADD COLUMN SupersedesId INTEGER NULL;");
        if (curatedMigrations.Count > 0)
        {
            await using var migrateCurated = connection.CreateCommand();
            migrateCurated.CommandText = string.Join("\n", curatedMigrations);
            await migrateCurated.ExecuteNonQueryAsync(cancellationToken);
        }

        if (!memoryColumns.Contains("EmbeddingJson") || !memoryColumns.Contains("EmbeddingModel"))
        {
            await using var migrateMemories = connection.CreateCommand();
            var migrations = new List<string>();
            if (!memoryColumns.Contains("EmbeddingJson"))
                migrations.Add("ALTER TABLE AsterMemories ADD COLUMN EmbeddingJson TEXT NULL;");
            if (!memoryColumns.Contains("EmbeddingModel"))
                migrations.Add("ALTER TABLE AsterMemories ADD COLUMN EmbeddingModel TEXT NULL;");
            migrateMemories.CommandText = string.Join("\n", migrations);
            await migrateMemories.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var memoryIndexes = connection.CreateCommand())
        {
            memoryIndexes.CommandText = """
                CREATE INDEX IF NOT EXISTS IX_AsterMemories_Status_UpdatedUtc
                    ON AsterMemories(Status, UpdatedUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_AsterMemories_Category_Status_UpdatedUtc
                    ON AsterMemories(Category, Status, UpdatedUtc DESC);
                """;
            await memoryIndexes.ExecuteNonQueryAsync(cancellationToken);
        }

    }
}