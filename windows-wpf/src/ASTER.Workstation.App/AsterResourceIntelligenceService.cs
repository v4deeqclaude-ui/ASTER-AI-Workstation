namespace ASTER.Workstation.App;

public sealed record AsterResourceProfile(
    int ProcessorCount,
    long AvailableMemoryBytes,
    int MaxConcurrentModelCalls,
    int MaxMemoryFacts,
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
        CancellationToken cancellationToken = default)
    {
        await ModelRequestGate.WaitAsync(cancellationToken);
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
        var skillCharacters = memoryGiB < 8 ? 6_000 : memoryGiB < 16 ? 9_000 : 12_000;

        return new AsterResourceProfile(
            cpu,
            memory,
            MaxConcurrentModelCalls: 1,
            MaxMemoryFacts: memoryFacts,
            MaxSkillContextCharacters: skillCharacters);
    }

    private static AsterResourceProfile DetectProfile()
    {
        var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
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
