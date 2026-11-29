using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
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
    bool LoopMidiRunning,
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
        var loopMidiRunning = Process.GetProcessesByName("loopMIDI").Length > 0;

        var message = installation is null
            ? "FL Studio не найдена. Проверь стандартную папку установки."
            : running
                ? "FL Studio обнаружена и запущена."
                : "FL Studio обнаружена. Программа пока не запущена.";

        if (scriptInstalled)
            message += " Скрипт ASTER установлен.";
        message += loopMidiRunning
            ? " Виртуальный MIDI-порт loopMIDI запущен."
            : " loopMIDI не запущен: для подключения без физической MIDI-клавиатуры понадобится виртуальный MIDI-порт.";

        return new FlStudioStatus(installation, running, scriptPath, scriptInstalled, loopMidiRunning, message);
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

    public async Task<FlStudioBridgeReply> SendBridgeCommandAsync(
        string command, object? arguments = null, TimeSpan? timeout = null)
    {
        var folder = GetBridgeRuntimeFolder();
        Directory.CreateDirectory(folder);
        var commandPath = Path.Combine(folder, "command.json");
        var id = Guid.NewGuid().ToString("N");
        var responsePath = Path.Combine(folder, "response_" + id + ".json");
        var payload = JsonSerializer.Serialize(new
        {
            id,
            command,
            args = arguments ?? new { }
        });
        var temporaryPath = commandPath + "." + id + ".tmp";
        await File.WriteAllTextAsync(temporaryPath, payload, new UTF8Encoding(false));
        File.Move(temporaryPath, commandPath, true);

        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(4));
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(responsePath))
            {
                var responseJson = await File.ReadAllTextAsync(responsePath);
                File.Delete(responsePath);
                var response = JsonSerializer.Deserialize<FlStudioBridgeReply>(responseJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return response ?? new FlStudioBridgeReply(id, false, "FL Studio вернула пустой ответ.");
            }
            await Task.Delay(100);
        }

        throw new TimeoutException("FL Studio не ответила. Проверь, что MIDI-скрипт ASTER выбран в MIDI Settings и перезагружен.");
    }

    private static string GetBridgeRuntimeFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ASTER", "FLStudio");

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
# ASTER local command bridge. Commands are read only from the user's LocalAppData folder.

import os
import json
import traceback
import transport
import ui
import channels
import patterns
import midi

_bridge_folder = os.path.join(os.environ.get("LOCALAPPDATA", os.path.expanduser("~")), "ASTER", "FLStudio")
_command_file = os.path.join(_bridge_folder, "command.json")

def _reply(request_id, ok, message):
    try:
        if not os.path.isdir(_bridge_folder):
            os.makedirs(_bridge_folder)
        target = os.path.join(_bridge_folder, "response_" + str(request_id) + ".json")
        temporary = target + ".tmp"
        with open(temporary, "w") as stream:
            json.dump({"id": request_id, "ok": bool(ok), "message": str(message)}, stream)
        os.replace(temporary, target)
    except Exception as error:
        print("ASTER bridge response error: " + str(error))

def _process_command():
    if not os.path.isfile(_command_file):
        return
    try:
        with open(_command_file, "r") as stream:
            request = json.load(stream)
        os.remove(_command_file)
    except Exception:
        return

    request_id = request.get("id", "unknown")
    command = request.get("command", "")
    args = request.get("args", {})
    try:
        if command == "ping":
            result = "Связь с FL Studio установлена. Версия: " + str(ui.getVersion())
        elif command == "play":
            transport.start()
            result = "Воспроизведение запущено."
        elif command == "stop":
            transport.stop()
            result = "Воспроизведение остановлено."
        elif command == "show_playlist":
            ui.showWindow(midi.widPlaylist)
            result = "Открыт Playlist."
        elif command == "show_channel_rack":
            ui.showWindow(midi.widChannelRack)
            result = "Открыт Channel Rack."
        elif command == "rename_channel":
            index = int(args.get("index", 0))
            name = str(args.get("name", ""))
            if index < 0 or index >= channels.channelCount(1) or not name:
                raise ValueError("Неверный номер канала или пустое имя.")
            channels.setChannelName(index, name, True)
            result = "Канал " + str(index + 1) + " переименован в " + name + "."
        elif command == "mute_channel":
            index = int(args.get("index", 0))
            muted = bool(args.get("muted", True))
            if index < 0 or index >= channels.channelCount(1):
                raise ValueError("Канал с таким номером не найден.")
            channels.muteChannel(index, 1 if muted else 0, True)
            result = ("Канал заглушён." if muted else "Звук канала включён.")
        elif command == "rename_pattern":
            index = int(args.get("index", 0))
            name = str(args.get("name", ""))
            if index < 0 or index >= patterns.patternCount() or not name:
                raise ValueError("Неверный номер паттерна или пустое имя.")
            patterns.setPatternName(index, name)
            result = "Паттерн переименован в " + name + "."
        else:
            raise ValueError("Неизвестная команда ASTER: " + str(command))
        _reply(request_id, True, result)
    except Exception as error:
        _reply(request_id, False, str(error))
        print("ASTER command error: " + traceback.format_exc())

def OnInit():
    if not os.path.isdir(_bridge_folder):
        os.makedirs(_bridge_folder)
    print("ASTER FL Studio Bridge: init ok")

def OnIdle():
    _process_command()

def OnDeInit():
    print("ASTER FL Studio Bridge: stopped")
""";
}

public sealed record FlStudioBridgeReply(string Id, bool Ok, string Message);
