using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ASTER.Workstation.App;

public sealed record AsterPerformanceSnapshot(
    long TotalPhysicalMemoryBytes,
    long AvailablePhysicalMemoryBytes,
    uint MemoryLoadPercent,
    long OllamaWorkingSetBytes,
    double OllamaCpuTimeMilliseconds,
    int OllamaProcessCount,
    long ApplicationWorkingSetBytes,
    int ProcessorCount)
{
    public long OllamaPrivateMemoryBytes { get; init; }
    public int OllamaRunnerProcessCount { get; init; }
}

/// <summary>
/// Reads live Windows resource information without changing system settings or processes.
/// </summary>
public static class AsterPerformanceManager
{
    public static AsterPerformanceSnapshot GetSnapshot()
    {
        var memory = TryGetMemoryStatus(out var status)
            ? status
            : default;

        long ollamaWorkingSet = 0;
        long ollamaPrivateMemory = 0;
        double ollamaCpuMilliseconds = 0;
        var runnerProcessCount = 0;
        var processIds = new HashSet<int>();

        foreach (var processName in new[] { "ollama", "ollama app", "ollama_llama_server", "ollama_llama_server_gpu" })
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(processName); }
            catch { continue; }

            foreach (var process in processes)
            {
                using (process)
                {
                    if (!processIds.Add(process.Id)) continue;
                    try
                    {
                        ollamaWorkingSet += process.WorkingSet64;
                        ollamaPrivateMemory += process.PrivateMemorySize64;
                        if (processName.StartsWith("ollama_llama_server", StringComparison.OrdinalIgnoreCase))
                            runnerProcessCount++;
                        ollamaCpuMilliseconds += process.TotalProcessorTime.TotalMilliseconds;
                    }
                    catch { }
                }
            }
        }

        long appWorkingSet = 0;
        try
        {
            using var current = Process.GetCurrentProcess();
            appWorkingSet = current.WorkingSet64;
        }
        catch { }

        var totalMemory = memory.ullTotalPhys > 0
            ? checked((long)Math.Min(memory.ullTotalPhys, (ulong)long.MaxValue))
            : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var availableMemory = memory.ullAvailPhys > 0
            ? checked((long)Math.Min(memory.ullAvailPhys, (ulong)long.MaxValue))
            : Math.Max(0, totalMemory - GC.GetTotalMemory(false));

        return new AsterPerformanceSnapshot(
            totalMemory,
            availableMemory,
            memory.dwMemoryLoad,
            ollamaWorkingSet,
            ollamaCpuMilliseconds,
            processIds.Count,
            appWorkingSet,
            Math.Max(1, Environment.ProcessorCount))
        {
            OllamaPrivateMemoryBytes = ollamaPrivateMemory,
            OllamaRunnerProcessCount = runnerProcessCount
        };
    }

    public static long GetAvailablePhysicalMemoryBytes() =>
        TryGetMemoryStatus(out var status) && status.ullAvailPhys > 0
            ? checked((long)Math.Min(status.ullAvailPhys, (ulong)long.MaxValue))
            : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    private static bool TryGetMemoryStatus(out MemoryStatusEx status)
    {
        status = new MemoryStatusEx
        {
            dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>()
        };

        try { return GlobalMemoryStatusEx(ref status); }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
