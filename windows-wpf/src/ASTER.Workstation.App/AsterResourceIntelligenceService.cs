namespace ASTER.Workstation.App;

public sealed record AsterResourceProfile(
    int ProcessorCount,
    long AvailableMemoryBytes,
    int MaxConcurrentModelCalls,
    int MaxMemoryFacts,
    int MaxHistoryMessages,
    int MaxSkillContextCharacters);

/// <summary>
/// Keeps local inference predictable on modest Windows hardware.
/// Model requests share one process-wide slot to avoid overlapping CPU/RAM spikes.
/// </summary>
public static class AsterResourceIntelligenceService
{
    private static readonly SemaphoreSlim ModelRequestGate = new(1, 1);
    private static readonly Lazy<AsterResourceProfile> DetectedProfile = new(DetectProfile);

    public static AsterResourceProfile GetProfile() => DetectedProfile.Value;

    public static async ValueTask<IDisposable> AcquireModelSlotAsync(
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        var waitTimeout = timeout ?? TimeSpan.FromMinutes(2);
        if (waitTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Время ожидания очереди должно быть больше нуля.");

        var acquired = await ModelRequestGate.WaitAsync(waitTimeout, cancellationToken);
        if (!acquired)
            throw new TimeoutException("Очередь локальной модели ASTER занята слишком долго. Запрос не был отправлен; попробуй ещё раз через несколько секунд.");

        return new ModelSlotLease();
    }

    public static AsterResourceProfile CreateProfile(long availableMemoryBytes, int processorCount)
    {
        var memory = availableMemoryBytes > 0
            ? availableMemoryBytes
            : 16L * 1024 * 1024 * 1024;
        var cpu = Math.Max(1, processorCount);
        var memoryGiB = memory / 1024d / 1024d / 1024d;

        var memoryFacts = memoryGiB < 8 ? 6 : memoryGiB < 16 ? 8 : 12;
        var historyMessages = memoryGiB < 8 ? 12 : memoryGiB < 16 ? 18 : 24;
        var skillCharacters = memoryGiB < 8 ? 6_000 : memoryGiB < 16 ? 9_000 : 12_000;

        return new AsterResourceProfile(
            cpu,
            memory,
            MaxConcurrentModelCalls: 1,
            MaxMemoryFacts: memoryFacts,
            MaxHistoryMessages: historyMessages,
            MaxSkillContextCharacters: skillCharacters);
    }

    private static AsterResourceProfile DetectProfile()
    {
        var memory = AsterPerformanceManager.GetAvailablePhysicalMemoryBytes();
        return CreateProfile(memory, Environment.ProcessorCount);
    }

    private sealed class ModelSlotLease : IDisposable
    {
        private SemaphoreSlim? _gate = ModelRequestGate;

        public void Dispose()
        {
            Interlocked.Exchange(ref _gate, null)?.Release();
        }
    }
}
