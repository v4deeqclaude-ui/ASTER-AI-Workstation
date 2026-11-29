using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace ASTER.Workstation.App;

public sealed record FlStudioInstallation(
    string ExecutablePath,
    string ProductVersion,
    string? InstallSource);

public sealed record FlStudioStatus(
    FlStudioInstallation? Installation,
    bool IsRunning,
    string? InstalledBridgeScript,
    bool BridgeScriptInstalled,
    string Message);

/// <summary>
/// First-stage FL Studio integration: discover the installed application,
/// launch it safely, and deploy the ASTER MIDI-controller script.
/// The script must still be selected in FL Studio MIDI Settings by the user.
/// </summary>
public sealed class FlStudioConnectorService
{
    private const string ScriptFolderName = "ASTER AI";
    private const string ScriptFileName = "device_aster_ai.py";
    private static readonly string[] RegistryKeys =
    [
        @"SOFTWARE\Image-Line\FL Studio",
        @"SOFTWARE\WOW6432Node\Image-Line\FL Studio",
        @"SOFTWARE\Image-Line\FL Studio 2025",
        @"SOFTWARE\WOW6432Node\Image-Line\FL Studio 2025"
    ];

    public FlStudioStatus Inspect()
    {
        var installation = DiscoverInstallation();
        var running = Process.GetProcessesByName("FL64").Length > 0
            || Process.GetProcessesByName("FL").Length > 0;
        var scriptPath = GetBridgeScriptPath();
        var scriptInstalled = File.Exists(scriptPath);

        var message = installation is null
            ? "FL Studio не найдена. Проверь стандартную папку установки."
            : running
                ? "FL Studio обнаружена и запущена."
                : "FL Studio обнаружена. Программа пока не запущена.";

        if (scriptInstalled)
            message += " Скрипт ASTER установлен; выбери его в MIDI Settings → Controller type.";

        return new FlStudioStatus(installation, running, scriptPath, scriptInstalled, message);
    }

    public FlStudioInstallation? DiscoverInstallation()
    {
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var keyPath in RegistryKeys)
            {
                try
                {
                    using var key = root.OpenSubKey(keyPath);
                    if (key is null) continue;

                    foreach (var valueName in new[] { "InstallDir", "InstallPath", "Path" })
                    {
                        var value = key.GetValue(valueName) as string;
                        var found = FindExecutableIn(value);
                        if (found is not null) return found;
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
            }
        }

        var appPathKeys = new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\FL64.exe",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\FL64.exe"
        };
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var keyPath in appPathKeys)
            {
                try
                {
                    using var key = root.OpenSubKey(keyPath);
                    var value = key?.GetValue(null) as string;
                    if (IsExecutable(value)) return CreateInstallation(value!, "Registry App Paths");
                }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
            }
        }

        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Image-Line", "FL Studio 2025", "FL64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Image-Line", "FL Studio 2025", "FL64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Image-Line", "FL Studio", "FL64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Image-Line", "FL Studio", "FL64.exe")
        };

        foreach (var candidate in candidates)
            if (File.Exists(candidate)) return CreateInstallation(candidate, "Standard installation path");

        return null;
    }

    public string InstallBridgeScript()
    {
        var destination = GetBridgeScriptPath();
        var directory = Path.GetDirectoryName(destination)
            ?? throw new InvalidOperationException("Не удалось определить папку MIDI-скриптов FL Studio.");
        Directory.CreateDirectory(directory);
        File.WriteAllText(destination, BridgeScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return destination;
    }

    public Process? Launch(FlStudioInstallation installation)
    {
        if (!File.Exists(installation.ExecutablePath))
            throw new FileNotFoundException("Исполняемый файл FL Studio больше не найден.", installation.ExecutablePath);

        return Process.Start(new ProcessStartInfo
        {
            FileName = installation.ExecutablePath,
            WorkingDirectory = Path.GetDirectoryName(installation.ExecutablePath)!,
            UseShellExecute = true
        });
    }

    public string GetBridgeScriptPath()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
            documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");

        return Path.Combine(documents, "Image-Line", "FL Studio", "Settings", "Hardware",
            ScriptFolderName, ScriptFileName);
    }

    private static FlStudioInstallation? FindExecutableIn(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return null;
        var normalized = Environment.ExpandEnvironmentVariables(directory.Trim().Trim('"'));
        var candidates = new[]
        {
            Path.Combine(normalized, "FL64.exe"),
            Path.Combine(normalized, "FL.exe"),
            Path.Combine(normalized, "FL Studio", "FL64.exe")
        };
        foreach (var candidate in candidates)
            if (File.Exists(candidate)) return CreateInstallation(candidate, "Image-Line registry");

        return null;
    }

    private static bool IsExecutable(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path.Trim().Trim('"'));

    private static FlStudioInstallation CreateInstallation(string path, string source)
    {
        var version = FileVersionInfo.GetVersionInfo(path).ProductVersion
            ?? FileVersionInfo.GetVersionInfo(path).FileVersion
            ?? "Версия не определена";
        return new FlStudioInstallation(Path.GetFullPath(path), version, source);
    }

    private const string BridgeScript = """
# name=ASTER AI Music Bridge
# ASTER first-stage integration script.
# After installing this file, select "ASTER AI Music Bridge (user)"
# in FL Studio: Options > MIDI settings > Controller type.

def OnInit():
    print("ASTER FL Studio Bridge: init ok")

def OnDeInit():
    print("ASTER FL Studio Bridge: stopped")
""";
}
