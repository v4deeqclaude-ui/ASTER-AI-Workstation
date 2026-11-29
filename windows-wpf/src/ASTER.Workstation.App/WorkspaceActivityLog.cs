using System.IO;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using ASTER.Workstation.Core.Services;

namespace ASTER.Workstation.App;

public static class WorkspaceActivityLog
{
    private const int MaxEntries = 1000;
    private static readonly ConcurrentQueue<string> Entries = new();
    private static readonly object FileSync = new();
    private const long MaxFileBytes = 2 * 1024 * 1024;
    private static string LogFile => Path.Combine(AppPaths.Root, "Logs", "aster-activity.log");

    public static event Action<string>? EntryAdded;

    public static IReadOnlyList<string> GetRecentEntries(int limit = 500) =>
        Entries.ToArray().TakeLast(Math.Clamp(limit, 1, MaxEntries)).ToArray();

    public static void Write(string source, string message)
    {
        var safe = (message ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        safe = Regex.Replace(safe, @"(?i)(bearer\s+|access[_ -]?token[=: ]+|refresh[_ -]?token[=: ]+|client[_ -]?secret[=: ]+|api[_ -]?key[=: ]+)[^\s,;]+", "$1[скрыто]");
        safe = Regex.Replace(safe, @"https?://[^\s""'<>]+", "[URL скрыт]", RegexOptions.IgnoreCase);
        if (safe.Length > 1000) safe = safe[..1000];
        var entry = $"[{DateTime.Now:HH:mm:ss}] [{source}] {safe}";
        Entries.Enqueue(entry);
        while (Entries.Count > MaxEntries) Entries.TryDequeue(out _);
        try
        {
            lock (FileSync)
            {
                var directory = Path.GetDirectoryName(LogFile)!;
                Directory.CreateDirectory(directory);
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length >= MaxFileBytes)
                {
                    for (var index = 3; index >= 1; index--)
                    {
                        var sourcePath = index == 1 ? LogFile : $"{LogFile}.{index - 1}";
                        var destination = $"{LogFile}.{index}";
                        if (File.Exists(sourcePath))
                        {
                            if (index == 3 && File.Exists(destination)) File.Delete(destination);
                            File.Move(sourcePath, destination, overwrite: true);
                        }
                    }
                }
                File.AppendAllText(LogFile, entry + Environment.NewLine);
            }
        }
        catch { /* Logging must never interrupt application work. */ }
        EntryAdded?.Invoke(entry);
    }
}
