using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using Microsoft.Win32;

namespace ASTER.Workstation.App;

public enum OllamaAutoStartStatus
{
    Started,
    AlreadyRunning,
    AnotherStartInProgress,
    NotInstalled,
    NotLocal,
    Cooldown,
    Failed
}

public sealed record OllamaAutoStartResult(OllamaAutoStartStatus Status, string Message, string? ExecutablePath = null);

public static class OllamaAutoStarter
{
    private static readonly ConcurrentDictionary<int, DateTimeOffset> LastAttempts = new();
    private static readonly TimeSpan AttemptCooldown = TimeSpan.FromSeconds(60);

    public static bool IsAllowedLoopbackEndpoint(string endpoint, out int port)
    {
        port = 0;
        if (!Uri.TryCreate(endpoint?.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        var host = uri.Host.Trim('[', ']');
        var isLoopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                         IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
        if (!isLoopback) return false;

        var parsedPort = uri.Port;
        if (parsedPort is < 1024 or > 65535) return false;
        port = parsedPort;
        return true;
    }

    public static Task<OllamaAutoStartResult> TryStartAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsAllowedLoopbackEndpoint(endpoint, out var port))
            return Task.FromResult(new OllamaAutoStartResult(
                OllamaAutoStartStatus.NotLocal,
                "Автозапуск разрешён только для localhost или loopback-адреса. Удалённый адрес не запускается."));

        if (IsOllamaProcessRunning())
            return Task.FromResult(new OllamaAutoStartResult(
                OllamaAutoStartStatus.AlreadyRunning,
                "Процесс Ollama уже запущен. ASTER продолжит проверять API и не будет создавать второй экземпляр."));

        var now = DateTimeOffset.UtcNow;
        if (LastAttempts.TryGetValue(port, out var previous) && now - previous < AttemptCooldown)
            return Task.FromResult(new OllamaAutoStartResult(
                OllamaAutoStartStatus.Cooldown,
                "Недавно уже предпринималась попытка запуска Ollama. ASTER продолжит проверять подключение."));

        using var mutex = new Mutex(false, $@"Local\ASTER.OllamaAutoStart.{port}");
        var ownsMutex = false;
        try
        {
            try { ownsMutex = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { ownsMutex = true; }

            if (!ownsMutex)
                return Task.FromResult(new OllamaAutoStartResult(
                    OllamaAutoStartStatus.AnotherStartInProgress,
                    "Другой экземпляр ASTER уже запускает Ollama."));

            if (IsOllamaProcessRunning())
                return Task.FromResult(new OllamaAutoStartResult(
                    OllamaAutoStartStatus.AlreadyRunning,
                    "Процесс Ollama уже запущен."));

            LastAttempts[port] = now;
            var executable = FindVerifiedExecutable();
            if (executable is null)
                return Task.FromResult(new OllamaAutoStartResult(
                    OllamaAutoStartStatus.NotInstalled,
                    "Локальная Ollama не найдена или её исполняемый файл не удалось безопасно проверить. Установи Ollama либо укажи работающий сервер в настройках."));

            cancellationToken.ThrowIfCancellationRequested();
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            startInfo.ArgumentList.Add("serve");
            startInfo.Environment["OLLAMA_HOST"] = $"127.0.0.1:{port}";

            using var process = Process.Start(startInfo);
            if (process is null)
                return Task.FromResult(new OllamaAutoStartResult(
                    OllamaAutoStartStatus.Failed,
                    "Windows не смогла запустить процесс Ollama.",
                    executable));

            WorkspaceActivityLog.Write("OLLAMA_AUTOSTART", $"Запущен локальный сервер Ollama: {Path.GetFileName(executable)}.");
            return Task.FromResult(new OllamaAutoStartResult(
                OllamaAutoStartStatus.Started,
                "ASTER запустил локальный сервер Ollama. Ожидается готовность API…",
                executable));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            WorkspaceActivityLog.Write("OLLAMA_AUTOSTART", "Не удалось автоматически запустить Ollama: " + ex.Message);
            return Task.FromResult(new OllamaAutoStartResult(
                OllamaAutoStartStatus.Failed,
                "Не удалось автоматически запустить Ollama: " + ex.Message));
        }
        finally
        {
            if (ownsMutex) mutex.ReleaseMutex();
        }
    }

    private static bool IsOllamaProcessRunning()
    {
        foreach (var name in new[] { "ollama", "ollama app" })
        {
            try
            {
                var processes = Process.GetProcessesByName(name);
                try { if (processes.Length > 0) return true; }
                finally { foreach (var process in processes) process.Dispose(); }
            }
            catch { }
        }
        return false;
    }

    private static string? FindVerifiedExecutable()
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama", "ollama.exe")
        };

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
            candidates.Add(Path.Combine(programFilesX86, "Ollama", "ollama.exe"));

        AddRegisteredInstallLocations(candidates);

        foreach (var candidate in candidates)
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var fullPath = Path.GetFullPath(candidate);
                var version = FileVersionInfo.GetVersionInfo(fullPath);
                var productMatches = (version.ProductName ?? "").Contains("Ollama", StringComparison.OrdinalIgnoreCase) ||
                                     (version.CompanyName ?? "").Contains("Ollama", StringComparison.OrdinalIgnoreCase) ||
                                     (version.FileDescription ?? "").Contains("Ollama", StringComparison.OrdinalIgnoreCase);
                if (productMatches) return fullPath;
            }
            catch { }
        }
        return null;
    }

    private static void AddRegisteredInstallLocations(HashSet<string> candidates)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive.Name == Registry.CurrentUser.Name
                        ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, view);
                    using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (uninstall is null) continue;
                    foreach (var subKeyName in uninstall.GetSubKeyNames())
                    {
                        using var appKey = uninstall.OpenSubKey(subKeyName);
                        var displayName = appKey?.GetValue("DisplayName") as string;
                        if (string.IsNullOrWhiteSpace(displayName) ||
                            !displayName.Contains("Ollama", StringComparison.OrdinalIgnoreCase)) continue;
                        var installLocation = appKey?.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(installLocation))
                            candidates.Add(Path.Combine(installLocation, "ollama.exe"));
                    }
                }
                catch { }
            }
        }
    }
}
