using System.Text.RegularExpressions;
using ASTER.Workstation.Data.Database;

namespace ASTER.Workstation.App;

public sealed class AsterMemoryEntry
{
    public long Id { get; set; }
    public string Category { get; set; } = "";
    public string Fact { get; set; } = "";
    public string SourceWorkspace { get; set; } = "";
    public double Confidence { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public int UseCount { get; set; }
    public string DisplayText => $"[{Category}] {Fact}";
}

public static class AsterMemoryService
{
    private static readonly string[] SensitiveMarkers =
    {
        "пароль", "password", "api key", "api-key", "токен", "token",
        "secret", "секретный ключ", "номер карты", "cvv"
    };

    private static readonly (string Marker, string Category)[] DurableMarkers =
    {
        ("я предпочитаю", "Предпочтения"),
        ("мне нравится", "Предпочтения"),
        ("мне не нравится", "Предпочтения"),
        ("я не люблю", "Предпочтения"),
        ("запомни", "Важное"),
        ("мой проект", "Проекты"),
        ("наш проект", "Проекты"),
        ("в проекте", "Проекты"),
        ("мы решили", "Решения"),
        ("я решил", "Решения"),
        ("мы используем", "Технологии"),
        ("я использую", "Технологии"),
        ("моя цель", "Цели"),
        ("моя программа", "Инструменты"),
        ("мой компьютер", "Оборудование")
    };

    public static async Task CaptureFromUserMessageAsync(SqliteDatabase database, string workspace, string message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 1200) return;
        var normalized = message.Trim();
        if (SensitiveMarkers.Any(x => normalized.Contains(x, StringComparison.OrdinalIgnoreCase))) return;
        if (normalized.Contains('?') || normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 4) return;

        var marker = DurableMarkers.FirstOrDefault(x => normalized.Contains(x.Marker, StringComparison.OrdinalIgnoreCase));
        if (marker == default) return;
        var fact = Regex.Replace(normalized, @"\s+", " ").Trim().TrimEnd('.', '!', ';');
        if (fact.Length < 12 || fact.Length > 500) return;

        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AsterMemories (Category, Fact, NormalizedFact, SourceWorkspace, Confidence, CreatedUtc, UpdatedUtc)
            VALUES ($category, $fact, $normalized, $workspace, $confidence, $now, $now)
            ON CONFLICT(NormalizedFact) DO UPDATE SET
                UpdatedUtc = excluded.UpdatedUtc,
                Confidence = MAX(AsterMemories.Confidence, excluded.Confidence),
                SourceWorkspace = excluded.SourceWorkspace;
            """;
        command.Parameters.AddWithValue("$category", marker.Category);
        command.Parameters.AddWithValue("$fact", fact);
        command.Parameters.AddWithValue("$normalized", fact.ToLowerInvariant());
        command.Parameters.AddWithValue("$workspace", workspace);
        command.Parameters.AddWithValue("$confidence", marker.Marker == "запомни" ? 0.98 : 0.82);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    public static async Task<List<AsterMemoryEntry>> GetAllAsync(SqliteDatabase database)
    {
        var items = new List<AsterMemoryEntry>();
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Category, Fact, SourceWorkspace, Confidence, CreatedUtc, UpdatedUtc, UseCount FROM AsterMemories ORDER BY UpdatedUtc DESC;";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) items.Add(ReadEntry(reader));
        return items;
    }

    public static async Task<List<AsterMemoryEntry>> SearchAsync(SqliteDatabase database, string query, int limit = 6)
    {
        var terms = Regex.Matches((query ?? "").ToLowerInvariant(), @"[\p{L}\p{N}]{3,}")
            .Select(x => x.Value).Distinct().Take(12).ToArray();
        if (terms.Length == 0) return new();
        var all = await GetAllAsync(database);
        return all.Select(entry => new
            {
                Entry = entry,
                Score = terms.Sum(term =>
                    (entry.Fact.Contains(term, StringComparison.OrdinalIgnoreCase) ? 3 : 0) +
                    (entry.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ? 1 : 0))
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Entry.UpdatedUtc)
            .Take(limit)
            .Select(x => x.Entry)
            .ToList();
    }

    public static async Task DeleteAsync(SqliteDatabase database, long id)
    {
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM AsterMemories WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task UpdateAsync(SqliteDatabase database, long id, string fact, string category)
    {
        if (string.IsNullOrWhiteSpace(fact)) throw new ArgumentException("Текст воспоминания не может быть пустым.");
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE AsterMemories SET Fact=$fact, NormalizedFact=$normalized, Category=$category, UpdatedUtc=$now WHERE Id=$id;";
        command.Parameters.AddWithValue("$fact", fact.Trim());
        command.Parameters.AddWithValue("$normalized", fact.Trim().ToLowerInvariant());
        command.Parameters.AddWithValue("$category", category.Trim());
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task MarkUsedAsync(SqliteDatabase database, IEnumerable<long> ids)
    {
        foreach (var id in ids)
        {
            await using var connection = database.CreateConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE AsterMemories SET LastUsedUtc=$now, UseCount=UseCount+1 WHERE Id=$id;";
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync();
        }
    }

    private static AsterMemoryEntry ReadEntry(Microsoft.Data.Sqlite.SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Category = reader.GetString(1),
        Fact = reader.GetString(2),
        SourceWorkspace = reader.GetString(3),
        Confidence = reader.GetDouble(4),
        CreatedUtc = DateTime.Parse(reader.GetString(5)),
        UpdatedUtc = DateTime.Parse(reader.GetString(6)),
        UseCount = reader.GetInt32(7)
    };
}
