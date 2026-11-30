using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

/// <summary>
/// Lightweight request routing and throttling for local performance-sensitive work.
/// It makes no model calls and never changes the meaning or permission of a request.
/// </summary>
public static class AsterPerformanceIntelligenceService
{
    private static readonly object BackfillGate = new();
    private static DateTime _lastEmbeddingBackfillUtc = DateTime.MinValue;

    private static readonly HashSet<string> SimpleSocialReplies = new(StringComparer.OrdinalIgnoreCase)
    {
        "привет", "здравствуйте", "доброе утро", "добрый день", "добрый вечер",
        "спасибо", "благодарю", "ок", "окей", "хорошо", "да", "нет", "ага",
        "понял", "понятно", "продолжай", "дальше", "давай", "hi", "hello",
        "thanks", "thank you", "ok", "okay", "yes", "no"
    };

    private static readonly string[] MemoryIntentMarkers =
    {
        "вспомни", "напомни", "что мы решили", "о чём мы говорили", "о чем мы говорили",
        "что я говорил", "что я просил", "мои предпочтения", "моя цель", "мой проект",
        "в прошлый раз", "раньше мы", "до этого мы", "как меня зовут", "кто я",
        "что ты помнишь", "что ты знаешь обо мне", "какие у меня предпочтения",
        "remember", "what did we decide", "my preference", "my project"
    };

    public static bool ShouldSearchMemory(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        var normalized = Regex.Replace(message.Trim().ToLowerInvariant(), @"[\s.!?,;:]+", " ").Trim();
        return !IsSimpleSocialReply(normalized);
    }

    private static bool IsSimpleSocialReply(string normalized)
    {
        if (SimpleSocialReplies.Contains(normalized)) return true;
        var tokenCount = Regex.Matches(normalized, @"[\p{L}\p{N}]{2,}").Count;
        return tokenCount <= 2 &&
            (normalized.StartsWith("спасибо ", StringComparison.OrdinalIgnoreCase) ||
             normalized.StartsWith("благодарю ", StringComparison.OrdinalIgnoreCase) ||
             normalized.StartsWith("thank you ", StringComparison.OrdinalIgnoreCase));
    }

    public static bool ShouldUseSemanticMemory(
        string? message,
        string? workspaceKey,
        bool isFollowUp,
        bool hasActiveTask)
    {
        if (!ShouldSearchMemory(message)) return false;

        var normalized = Regex.Replace(message!.Trim().ToLowerInvariant(), @"[\s.!?,;:]+", " ");

        if (MemoryIntentMarkers.Any(marker => normalized.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            return true;

        var tokenCount = Regex.Matches(normalized, @"[\p{L}\p{N}]{2,}").Count;
        if (tokenCount == 0) return false;
        if (isFollowUp || hasActiveTask) return true;

        // Ordinary chat already receives lexical memory retrieval. Embedding every
        // multi-word message adds a serialized Ollama request before the answer.
        // Reserve semantic inference for explicit recall, follow-ups, active tasks,
        // and non-chat workspaces where project context is materially useful.
        return !string.Equals(workspaceKey, "CHAT", StringComparison.OrdinalIgnoreCase) && tokenCount >= 2;
    }

    /// <summary>
    /// Allows one missing-memory-embedding backfill per interval instead of checking
    /// and embedding another record on every chat message.
    /// </summary>
    public static bool TryBeginEmbeddingBackfill(TimeSpan? minimumInterval = null, DateTime? nowUtc = null)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var interval = minimumInterval ?? TimeSpan.FromMinutes(10);
        if (interval < TimeSpan.Zero) interval = TimeSpan.Zero;

        lock (BackfillGate)
        {
            if (now - _lastEmbeddingBackfillUtc < interval)
                return false;

            _lastEmbeddingBackfillUtc = now;
            return true;
        }
    }

    public static void ResetBackfillThrottleForTests()
    {
        lock (BackfillGate) _lastEmbeddingBackfillUtc = DateTime.MinValue;
    }
}
