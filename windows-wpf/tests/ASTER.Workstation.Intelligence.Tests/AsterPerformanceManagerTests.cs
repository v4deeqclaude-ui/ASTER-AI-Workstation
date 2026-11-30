using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterPerformanceManagerTests
{
    [Fact]
    public void GetSnapshot_ReturnsSafeLiveResourceValues()
    {
        var snapshot = AsterPerformanceManager.GetSnapshot();

        Assert.True(snapshot.TotalPhysicalMemoryBytes > 0);
        Assert.InRange(snapshot.AvailablePhysicalMemoryBytes, 0, snapshot.TotalPhysicalMemoryBytes);
        Assert.InRange(snapshot.MemoryLoadPercent, 0u, 100u);
        Assert.True(snapshot.OllamaWorkingSetBytes >= 0);
        Assert.True(snapshot.OllamaPrivateMemoryBytes >= 0);
        Assert.True(snapshot.OllamaRunnerProcessCount >= 0);
        Assert.True(snapshot.OllamaCpuTimeMilliseconds >= 0);
        Assert.True(snapshot.OllamaProcessCount >= 0);
        Assert.True(snapshot.ApplicationWorkingSetBytes > 0);
        Assert.True(snapshot.ProcessorCount > 0);
    }
}
