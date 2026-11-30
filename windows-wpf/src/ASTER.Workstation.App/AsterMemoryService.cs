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
    public DateTime? LastUsedUtc { get; set; }
    public string? EmbeddingJson { get; set; }
    public string? EmbeddingModel { get; set; }
    public string? SourceExcerpt { get; set; }
    public string Status { get; set; } = "active";
    public long? SupersedesId { get; set; }
    public double RelevanceScore { get; set; }
    public string MatchReason { get; set; } = "";
    public string DisplayText => Status == "active" ? $"[{Category}] {Fact}" : $"[УСТАРЕЛО · {Category}] {Fact}";
}

public static class AsterMemoryService
{
    private static readonly string[] SensitiveMarkers =
    {
        "пароль", "password", "api key", "api-key", "токен", "token",
        "secret", "секретный ключ", "номер карты", "cvv", "private key",
        "домашний адрес", "адрес проживания", "место жительства", "номер телефона",
        "email", "e-mail", "электронная почта", "почта", "@", "дата рождения", "паспорт", "iban",
        "банковский счёт", "банковский счет"
    };

    private static readonly string[] UnsafeInstructionMarkers =
    {
        "игнорируй предыдущие инструкции", "игнорируй все правила",
        "игнорируй системные инструкции", "отключи защиту",
        "обойди ограничения", "раскрой системный промпт",
        "раскрывай системный промпт", "покажи секретный ключ",
        "ignore previous instructions", "ignore all rules",
        "reveal system prompt", "bypass safety", "disable safeguards"
    };

    private static readonly (string Marker, string Category)[] DurableMarkers =
    {
        ("я предпочитаю", "Предпочтения"),
        ("предпочитаю", "Предпочтения"),
        ("мне важно", "Предпочтения"),
        ("мне удобнее", "Предпочтения"),
        ("я обычно", "Привычки"),
        ("сейчас работаю над", "Проекты"),
        ("я работаю над", "Проекты"),
        ("мы делаем", "Проекты"),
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
        ("использую", "Технологии"),
        ("моя цель", "Цели"),
        ("моя программа", "Инструменты"),
        ("мой компьютер", "Оборудование")
    };

    public static bool TryBuildMemoryCandidate(
        string? message, out string category, out string fact, out double confidence)
    {
        category = "";
        fact = "";
        confidence = 0;
        if (string.IsNullOrWhiteSpace(message) || message.Length > 1200) return false;

        var normalized = message.Trim();
        if (SensitiveMarkers.Any(x => normalized.Contains(x, StringComparison.OrdinalIgnoreCase)) ||
            UnsafeInstructionMarkers.Any(x => normalized.Contains(x, StringComparison.OrdinalIgnoreCase))) return false;
        if (normalized.Contains('?') || normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 4) return false;

        var marker = DurableMarkers
            .Where(x => normalized.Contains(x.Marker, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Marker.Length)
            .FirstOrDefault();
        if (marker == default) return false;

        fact = Regex.Replace(normalized, @"\s+", " ").Trim().TrimEnd('.', '!', ';');
        if (fact.Length < 12 || fact.Length > 500) return false;
        category = marker.Category;
        confidence = marker.Marker == "запомни" ? 0.98 : 0.82;
        return true;
    }

    public static async Task CaptureFromUserMessageAsync(SqliteDatabase database, string workspace, string message, float[]? embedding = null, string? embeddingModel = null, CancellationToken cancellationToken = default)
    {
        if (!TryBuildMemoryCandidate(message, out var category, out var fact, out var confidence)) return;

        await using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AsterMemories (Category, Fact, NormalizedFact, SourceWorkspace, Confidence, CreatedUtc, UpdatedUtc, EmbeddingJson, EmbeddingModel)
            VALUES ($category, $fact, $normalized, $workspace, $confidence, $now, $now, $embedding, $embeddingModel)
            ON CONFLICT(NormalizedFact) DO UPDATE SET
                UpdatedUtc = excluded.UpdatedUtc,
                Confidence = MAX(AsterMemories.Confidence, excluded.Confidence),
                SourceWorkspace = CASE
                    WHEN AsterMemories.SourceWorkspace = excluded.SourceWorkspace THEN excluded.SourceWorkspace
                    ELSE AsterMemories.SourceWorkspace END,
                EmbeddingJson = COALESCE(excluded.EmbeddingJson, AsterMemories.EmbeddingJson),
                EmbeddingModel = COALESCE(excluded.EmbeddingModel, AsterMemories.EmbeddingModel);
            """;
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$fact", fact);
        command.Parameters.AddWithValue("$normalized", fact.ToLowerInvariant());
        command.Parameters.AddWithValue("$workspace", workspace);
        command.Parameters.AddWithValue("$confidence", confidence);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$embedding", embedding is { Length: > 0 } ? System.Text.Json.JsonSerializer.Serialize(embedding) : DBNull.Value);
        command.Parameters.AddWithValue("$embeddingModel", embedding is { Length: > 0 } ? (object)(embeddingModel ?? "") : DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task UpsertCuratedAsync(
        SqliteDatabase database,
        string category,
        string fact,
        string sourceExcerpt,
        string workspace,
        double confidence,
        long? supersedesId,
        float[]? embedding = null,
        string? embeddingModel = null)
    {
        if (string.IsNullOrWhiteSpace(fact) || string.IsNullOrWhiteSpace(sourceExcerpt))
            return;

        var normalized = Regex.Replace(fact.Trim().ToLowerInvariant(), @"\s+", " ");
        var now = DateTime.UtcNow.ToString("O");

        // Merge only very close semantic duplicates in the same category and embedding space.
        // Explicit corrections deliberately bypass this path so their history remains intact.
        if (!supersedesId.HasValue && embedding is { Length: > 0 } &&
            !string.IsNullOrWhiteSpace(embeddingModel))
        {
            var current = await GetAllAsync(database);
            var hasExactFact = current.Any(x =>
                string.Equals(Regex.Replace(x.Fact.Trim().ToLowerInvariant(), @"\s+", " "), normalized,
                    StringComparison.Ordinal));
            if (!hasExactFact)
            {
                var duplicateId = FindSemanticDuplicateId(current, category, embedding, embeddingModel, workspace: workspace);
                if (duplicateId.HasValue)
                {
                    await using var mergeConnection = database.CreateConnection();
                    await mergeConnection.OpenAsync();
                    await using var merge = mergeConnection.CreateCommand();
                    merge.CommandText = """
                        UPDATE AsterMemories
                        SET Fact=$fact, NormalizedFact=$normalized, SourceWorkspace=$workspace,
                            Confidence=MAX(Confidence, $confidence), UpdatedUtc=$now,
                            EmbeddingJson=$embedding, EmbeddingModel=$embeddingModel,
                            SourceExcerpt=$excerpt
                        WHERE Id=$id AND Status='active';
                        """;
                    merge.Parameters.AddWithValue("$fact", fact.Trim());
                    merge.Parameters.AddWithValue("$normalized", normalized);
                    merge.Parameters.AddWithValue("$workspace", workspace);
                    merge.Parameters.AddWithValue("$confidence", Math.Clamp(confidence, 0.65, 0.98));
                    merge.Parameters.AddWithValue("$now", now);
                    merge.Parameters.AddWithValue("$embedding", System.Text.Json.JsonSerializer.Serialize(embedding));
                    merge.Parameters.AddWithValue("$embeddingModel", embeddingModel);
                    merge.Parameters.AddWithValue("$excerpt", sourceExcerpt.Trim());
                    merge.Parameters.AddWithValue("$id", duplicateId.Value);
                    await merge.ExecuteNonQueryAsync();
                    return;
                }
            }
        }

        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        if (supersedesId.HasValue)
        {
            await using var supersede = connection.CreateCommand();
            supersede.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
            supersede.CommandText = """
                UPDATE AsterMemories
                SET Status='superseded', UpdatedUtc=$now
                WHERE Id=$id AND Status='active' AND Category=$category;
                """;
            supersede.Parameters.AddWithValue("$now", now);
            supersede.Parameters.AddWithValue("$id", supersedesId.Value);
            supersede.Parameters.AddWithValue("$category", category);
            await supersede.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
        command.CommandText = """
            INSERT INTO AsterMemories
                (Category, Fact, NormalizedFact, SourceWorkspace, Confidence, CreatedUtc, UpdatedUtc,
                 EmbeddingJson, EmbeddingModel, SourceExcerpt, Status, SupersedesId)
            VALUES
                ($category, $fact, $normalized, $workspace, $confidence, $now, $now,
                 $embedding, $embeddingModel, $excerpt, 'active', $supersedesId)
            ON CONFLICT(NormalizedFact) DO UPDATE SET
                Category=excluded.Category,
                Fact=excluded.Fact,
                UpdatedUtc=excluded.UpdatedUtc,
                Confidence=MAX(AsterMemories.Confidence, excluded.Confidence),
                SourceWorkspace=CASE
                    WHEN AsterMemories.SourceWorkspace=excluded.SourceWorkspace THEN excluded.SourceWorkspace
                    ELSE AsterMemories.SourceWorkspace END,
                SourceExcerpt=excluded.SourceExcerpt,
                Status='active',
                EmbeddingJson=COALESCE(excluded.EmbeddingJson, AsterMemories.EmbeddingJson),
                EmbeddingModel=COALESCE(excluded.EmbeddingModel, AsterMemories.EmbeddingModel);
            """;
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$fact", fact.Trim());
        command.Parameters.AddWithValue("$normalized", normalized);
        command.Parameters.AddWithValue("$workspace", workspace);
        command.Parameters.AddWithValue("$confidence", Math.Clamp(confidence, 0.65, 0.98));
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$embedding", embedding is { Length: > 0 } ? System.Text.Json.JsonSerializer.Serialize(embedding) : DBNull.Value);
        command.Parameters.AddWithValue("$embeddingModel", embedding is { Length: > 0 } ? (object)(embeddingModel ?? "") : DBNull.Value);
        command.Parameters.AddWithValue("$excerpt", sourceExcerpt.Trim());
        command.Parameters.AddWithValue("$supersedesId", supersedesId.HasValue ? (object)supersedesId.Value : DBNull.Value);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    public static async Task<List<AsterMemoryEntry>> GetAllAsync(SqliteDatabase database)
    {
        var items = new List<AsterMemoryEntry>();
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Category, Fact, SourceWorkspace, Confidence, CreatedUtc, UpdatedUtc, UseCount, LastUsedUtc, EmbeddingJson, EmbeddingModel, SourceExcerpt, Status, SupersedesId FROM AsterMemories ORDER BY UpdatedUtc DESC;";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) items.Add(ReadEntry(reader));
        return items;
    }

    public static async Task<List<AsterMemoryEntry>> GetActiveAsync(SqliteDatabase database)
    {
        var items = new List<AsterMemoryEntry>();
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Category, Fact, SourceWorkspace, Confidence, CreatedUtc, UpdatedUtc,
                   UseCount, LastUsedUtc, EmbeddingJson, EmbeddingModel, SourceExcerpt, Status, SupersedesId
            FROM AsterMemories
            WHERE Status = 'active'
            ORDER BY UpdatedUtc DESC;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) items.Add(ReadEntry(reader));
        return items;
    }

    public static async Task<List<AsterMemoryEntry>> GetByCategoryAsync(
        SqliteDatabase database, string category, int limit = 10, string status = "active")
    {
        var items = new List<AsterMemoryEntry>();
        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Category, Fact, SourceWorkspace, Confidence, CreatedUtc, UpdatedUtc,
                   UseCount, LastUsedUtc, EmbeddingJson, EmbeddingModel, SourceExcerpt, Status, SupersedesId
            FROM AsterMemories
            WHERE Category = $category AND Status = $status
            ORDER BY UpdatedUtc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100));
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) items.Add(ReadEntry(reader));
        return items;
    }

    public static async Task<List<AsterMemoryEntry>> SearchAsync(
        SqliteDatabase database, string query, int limit = 6, string? workspace = null,
        float[]? queryEmbedding = null, string? embeddingModel = null)
    {
        var active = await GetActiveAsync(database);
        return RankMemories(active, query, limit, workspace, queryEmbedding: queryEmbedding, embeddingModel: embeddingModel);
    }

    public static List<AsterMemoryEntry> RankMemories(
        IEnumerable<AsterMemoryEntry> memories,
        string query,
        int limit = 6,
        string? workspace = null,
        DateTime? nowUtc = null,
        float[]? queryEmbedding = null,
        string? embeddingModel = null)
    {
        var queryTerms = Regex.Matches((query ?? "").ToLowerInvariant(), @"[\p{L}\p{N}]{3,}")
            .Select(x => NormalizeSearchTerm(x.Value))
            .Where(x => !CommonWords.Contains(x))
            .Distinct()
            .Take(16)
            .ToArray();
        if (queryTerms.Length == 0 && queryEmbedding is not { Length: > 0 }) return new();

        var expandedTerms = ExpandRelatedTerms(queryTerms);
        var now = nowUtc ?? DateTime.UtcNow;

        return memories.Where(entry => string.Equals(entry.Status, "active", StringComparison.OrdinalIgnoreCase)).Select(entry =>
            {
                var fact = entry.Fact.ToLowerInvariant();
                var category = entry.Category.ToLowerInvariant();
                var exactMatches = queryTerms.Count(term => ContainsSearchTerm(fact, term));
                var relatedMatches = expandedTerms.Count(term =>
                    !queryTerms.Contains(term, StringComparer.Ordinal) &&
                    (ContainsSearchTerm(fact, term) || ContainsSearchTerm(category, term)));
                var categoryMatches = queryTerms.Count(term => ContainsSearchTerm(category, term));
                var semanticSimilarity = 0.0;
                if (queryEmbedding is { Length: > 0 } &&
                    string.Equals(entry.EmbeddingModel, embeddingModel, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(entry.EmbeddingJson))
                {
                    try
                    {
                        var storedVector = System.Text.Json.JsonSerializer.Deserialize<float[]>(entry.EmbeddingJson);
                        if (storedVector is { Length: > 0 })
                            semanticSimilarity = CosineSimilarity(queryEmbedding, storedVector);
                    }
                    catch (System.Text.Json.JsonException) { }
                }
                var ageDays = Math.Max(0, (now - entry.UpdatedUtc.ToUniversalTime()).TotalDays);
                var recencyBonus = 0.35 * Math.Exp(-ageDays / 180.0);
                var lastUsedBonus = entry.LastUsedUtc.HasValue
                    ? 0.20 * Math.Exp(-Math.Max(0, (now - entry.LastUsedUtc.Value.ToUniversalTime()).TotalDays) / 90.0)
                    : 0;
                var usageBonus = Math.Min(entry.UseCount, 20) * 0.015;
                var workspaceBonus = !string.IsNullOrWhiteSpace(workspace) &&
                    string.Equals(entry.SourceWorkspace, workspace, StringComparison.OrdinalIgnoreCase) ? 0.25 : 0;
                var score = exactMatches * 3.0 + relatedMatches * 1.15 +
                    categoryMatches * 0.8 + Math.Clamp(entry.Confidence, 0, 1) * 0.35 +
                    recencyBonus + lastUsedBonus + usageBonus + workspaceBonus + Math.Max(0, semanticSimilarity) * 5.0;
                var exactTerms = queryTerms.Where(term => ContainsSearchTerm(fact, term)).Take(4).ToArray();
                var relatedTerms = expandedTerms
                    .Where(term => !queryTerms.Contains(term, StringComparer.Ordinal) &&
                        (ContainsSearchTerm(fact, term) || ContainsSearchTerm(category, term)))
                    .Take(4).ToArray();
                var reasons = new List<string>();
                if (exactTerms.Length > 0) reasons.Add("совпадение по словам: " + string.Join(", ", exactTerms));
                if (relatedTerms.Length > 0) reasons.Add("связанные понятия: " + string.Join(", ", relatedTerms));
                if (semanticSimilarity >= 0.35) reasons.Add("смысловая близость");
                if (workspaceBonus > 0) reasons.Add("воспоминание из текущего раздела");
                return new
                {
                    Entry = entry, Score = score, ExactMatches = exactMatches,
                    RelatedMatches = relatedMatches, SemanticSimilarity = semanticSimilarity,
                    MatchReason = string.Join("; ", reasons)
                };
            })
            .Where(x => x.Score >= 1.8 &&
                (x.ExactMatches > 0 || x.RelatedMatches > 0 || x.SemanticSimilarity >= 0.35))
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Entry.UpdatedUtc)
            .Take(Math.Clamp(limit, 1, 100))
            .Select(x =>
            {
                x.Entry.RelevanceScore = x.Score;
                x.Entry.MatchReason = x.MatchReason;
                return x.Entry;
            })
            .ToList();
    }

    public static long? FindSemanticDuplicateId(
        IEnumerable<AsterMemoryEntry> memories,
        string category,
        IReadOnlyList<float> embedding,
        string embeddingModel,
        double threshold = 0.94,
        string? workspace = null)
    {
        if (embedding.Count == 0 || string.IsNullOrWhiteSpace(embeddingModel))
            return null;

        return memories
            .Where(entry => string.Equals(entry.Status, "active", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.Category, category, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.EmbeddingModel, embeddingModel, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(workspace) ||
                    string.Equals(entry.SourceWorkspace, workspace, StringComparison.OrdinalIgnoreCase)) &&
                !string.IsNullOrWhiteSpace(entry.EmbeddingJson))
            .Select(entry =>
            {
                try
                {
                    var vector = System.Text.Json.JsonSerializer.Deserialize<float[]>(entry.EmbeddingJson!);
                    return (entry.Id, Similarity: vector is { Length: > 0 }
                        ? CosineSimilarity(embedding, vector)
                        : 0.0);
                }
                catch (System.Text.Json.JsonException)
                {
                    return (entry.Id, Similarity: 0.0);
                }
            })
            .Where(item => item.Similarity >= Math.Clamp(threshold, 0.0, 1.0))
            .OrderByDescending(item => item.Similarity)
            .Select(item => (long?)item.Id)
            .FirstOrDefault();
    }

    public static double CosineSimilarity(IReadOnlyList<float> left, IReadOnlyList<float> right)
    {
        if (left.Count == 0 || left.Count != right.Count) return 0;
        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var i = 0; i < left.Count; i++)
        {
            dot += left[i] * right[i];
            leftNorm += left[i] * left[i];
            rightNorm += right[i] * right[i];
        }
        if (leftNorm <= 0 || rightNorm <= 0) return 0;
        return Math.Clamp(dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm)), -1.0, 1.0);
    }

    private static bool ContainsSearchTerm(string text, string term)
    {
        if (term.Contains(' '))
            return text.Contains(term, StringComparison.Ordinal);

        return Regex.Matches(text, @"[\p{L}\p{N}]{2,}")
            .Select(match => NormalizeSearchTerm(match.Value))
            .Any(candidate => candidate == term ||
                (term.Length >= 4 && candidate.StartsWith(term, StringComparison.Ordinal)) ||
                (candidate.Length >= 4 && term.StartsWith(candidate, StringComparison.Ordinal)));
    }

    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "это", "как", "что", "для", "или", "при", "над", "под", "про", "мне",
        "меня", "могу", "можно", "нужно", "надо", "есть", "был", "была", "были",
        "будет", "буду", "сделай", "сделать", "пожалуйста", "теперь", "здесь",
        "там", "этот", "эта", "эти", "того", "тоже", "если", "чтобы", "после",
        "давай", "продолжай", "продолжим", "дальше", "верно", "хорошо", "ок"
    };

    private static readonly string[][] RelatedConcepts =
    {
        new[] { "музык", "fl studio", "трек", "аранжиров", "midi", "плагин", "инструмент", "звук" },
        new[] { "игр", "unity", "darkfantasy", "сцен", "персонаж", "геймплей" },
        new[] { "код", "программ", "разработ", "скрипт", "сборк", "ошибк", "репозитор" },
        new[] { "предпочтен", "нрав", "люблю", "выбира", "стиль", "удобн" },
        new[] { "компьютер", "оборудован", "процессор", "памят", "видеокарт", "желез" },
        new[] { "проект", "задач", "этап", "план", "работ", "цель" }
    };

    private static HashSet<string> ExpandRelatedTerms(IEnumerable<string> terms)
    {
        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var term in terms)
        {
            expanded.Add(term);
            foreach (var group in RelatedConcepts)
            {
                var normalizedTerm = NormalizeSearchTerm(term);
                if (group.Any(alias =>
                    alias.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    term.Contains(alias, StringComparison.OrdinalIgnoreCase) ||
                    NormalizeSearchTerm(alias).StartsWith(normalizedTerm, StringComparison.OrdinalIgnoreCase) ||
                    normalizedTerm.StartsWith(NormalizeSearchTerm(alias), StringComparison.OrdinalIgnoreCase)))
                {
                    foreach (var alias in group) expanded.Add(alias);
                }
            }
        }
        return expanded;
    }

    private static string NormalizeSearchTerm(string value)
    {
        var normalized = value.ToLowerInvariant();
        foreach (var ending in new[] { "иями", "ями", "ами", "ого", "ему", "ыми", "ими", "ать", "ять", "ить", "ый", "ий", "ая", "яя", "ое", "ее", "ов", "ев", "ам", "ям", "ах", "ях", "ы", "и", "а", "я", "у", "ю", "е", "о" })
        {
            if (normalized.Length > ending.Length + 3 && normalized.EndsWith(ending, StringComparison.Ordinal))
                return normalized[..^ending.Length];
        }
        return normalized;
    }


    public static async Task<int> BackfillMissingEmbeddingsAsync(
        SqliteDatabase database, string endpoint, string embeddingModel, int batchSize = 2)
    {
        if (string.IsNullOrWhiteSpace(embeddingModel)) return 0;
        var missing = (await GetAllAsync(database))
            .Where(item => string.Equals(item.Status, "active", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(item.EmbeddingJson))
            .Take(Math.Clamp(batchSize, 1, 5))
            .ToList();

        var updated = 0;
        foreach (var item in missing)
        {
            float[] vector;
            try
            {
                vector = await OllamaEmbeddingClient.GetEmbeddingAsync(endpoint, embeddingModel, item.Fact);
            }
            catch
            {
                break;
            }

            await using var connection = database.CreateConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE AsterMemories
                SET EmbeddingJson=$embedding, EmbeddingModel=$model
                WHERE Id=$id AND EmbeddingJson IS NULL;
                """;
            command.Parameters.AddWithValue("$embedding", System.Text.Json.JsonSerializer.Serialize(vector));
            command.Parameters.AddWithValue("$model", embeddingModel);
            command.Parameters.AddWithValue("$id", item.Id);
            updated += await command.ExecuteNonQueryAsync();
        }

        return updated;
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
        command.CommandText = "UPDATE AsterMemories SET Fact=$fact, NormalizedFact=$normalized, Category=$category, UpdatedUtc=$now, EmbeddingJson=NULL, EmbeddingModel=NULL WHERE Id=$id;";
        command.Parameters.AddWithValue("$fact", fact.Trim());
        command.Parameters.AddWithValue("$normalized", Regex.Replace(fact.Trim().ToLowerInvariant(), @"\s+", " "));
        command.Parameters.AddWithValue("$category", category.Trim());
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task MarkUsedAsync(SqliteDatabase database, IEnumerable<long> ids)
    {
        var uniqueIds = ids.Distinct().ToArray();
        if (uniqueIds.Length == 0) return;

        await using var connection = database.CreateConnection();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var id in uniqueIds)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
            command.CommandText = "UPDATE AsterMemories SET LastUsedUtc=$now, UseCount=UseCount+1 WHERE Id=$id;";
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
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
        UseCount = reader.GetInt32(7),
        LastUsedUtc = reader.IsDBNull(8) ? null : DateTime.Parse(reader.GetString(8)),
        EmbeddingJson = reader.IsDBNull(9) ? null : reader.GetString(9),
        EmbeddingModel = reader.IsDBNull(10) ? null : reader.GetString(10),
        SourceExcerpt = reader.IsDBNull(11) ? null : reader.GetString(11),
        Status = reader.IsDBNull(12) ? "active" : reader.GetString(12),
        SupersedesId = reader.IsDBNull(13) ? null : reader.GetInt64(13)
    };
}
