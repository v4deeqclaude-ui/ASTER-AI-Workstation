using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterResourceIntelligenceTests
{
    [Fact]
    public void CreateProfile_UsesSmallerBudgetsForLowMemoryDevices()
    {
        var profile = AsterResourceIntelligenceService.CreateProfile(
            4L * 1024 * 1024 * 1024, processorCount: 4);

        Assert.Equal(1, profile.MaxConcurrentModelCalls);
        Assert.Equal(6, profile.MaxMemoryFacts);
        Assert.Equal(12, profile.MaxHistoryMessages);
        Assert.Equal(6_000, profile.MaxSkillContextCharacters);
        Assert.Equal(4, profile.ProcessorCount);
    }

    [Fact]
    public void CreateProfile_UsesBalancedBudgetsForMidrangeDevices()
    {
        var profile = AsterResourceIntelligenceService.CreateProfile(
            12L * 1024 * 1024 * 1024, processorCount: 8);

        Assert.Equal(8, profile.MaxMemoryFacts);
        Assert.Equal(18, profile.MaxHistoryMessages);
        Assert.Equal(9_000, profile.MaxSkillContextCharacters);
        Assert.Equal(1, profile.MaxConcurrentModelCalls);
    }

    [Fact]
    public void CreateProfile_KeepsUpperBudgetsBoundedEvenOnLargeDevices()
    {
        var profile = AsterResourceIntelligenceService.CreateProfile(
            64L * 1024 * 1024 * 1024, processorCount: 32);

        Assert.Equal(12, profile.MaxMemoryFacts);
        Assert.Equal(24, profile.MaxHistoryMessages);
        Assert.Equal(12_000, profile.MaxSkillContextCharacters);
        Assert.Equal(1, profile.MaxConcurrentModelCalls);
    }

    [Fact]
    public async Task AcquireModelSlotAsync_SerializesLocalModelRequests()
    {
        var first = await AsterResourceIntelligenceService.AcquireModelSlotAsync();
        try
        {
            var secondTask = AsterResourceIntelligenceService.AcquireModelSlotAsync().AsTask();
            await Task.Delay(50);
            Assert.False(secondTask.IsCompleted);

            first.Dispose();
            using var second = await secondTask.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            first.Dispose();
        }
    }

    [Fact]
    public async Task AcquireModelSlotAsync_TimesOutWhenQueueRemainsOccupied()
    {
        using var first = await AsterResourceIntelligenceService.AcquireModelSlotAsync();

        await Assert.ThrowsAsync<TimeoutException>(async () =>
            await AsterResourceIntelligenceService.AcquireModelSlotAsync(
                timeout: TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public async Task AcquireModelSlotAsync_ObservesCancellation()
    {
        using var first = await AsterResourceIntelligenceService.AcquireModelSlotAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await AsterResourceIntelligenceService.AcquireModelSlotAsync(cancellation.Token));
    }
}
