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
    string Message);

public sealed record FlStudioCommandResult(
    string CommandId,
    bool ResponseReceived,
    bool Succeeded,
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
    private static readonly SemaphoreSlim BridgeCommandGate = new(1, 1);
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

    public string SendBridgeCommand(string action, object? parameters = null)
    {
        if (!File.Exists(GetBridgeScriptPath()))
            throw new InvalidOperationException("Скрипт ASTER Bridge не установлен. Сначала установи его в музыкальной мастерской.");

        var directory = Path.GetDirectoryName(GetBridgeScriptPath())
            ?? throw new InvalidOperationException("Не удалось определить папку ASTER Bridge.");
        Directory.CreateDirectory(directory);
        var commandPath = Path.Combine(directory, "aster_command.json");
        var temporaryPath = commandPath + ".tmp";
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid().ToString("N"),
            action,
            parameters
        });
        File.WriteAllText(temporaryPath, payload, new UTF8Encoding(false));
        File.Move(temporaryPath, commandPath, overwrite: true);
        return commandPath;
    }

    public async Task<FlStudioCommandResult> SendBridgeCommandAsync(
        string action,
        object? parameters = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        await BridgeCommandGate.WaitAsync(cancellationToken);
        string? pendingTemporaryPath = null;
        try
        {
            var scriptPath = GetBridgeScriptPath();
            if (!File.Exists(scriptPath))
                throw new InvalidOperationException("Скрипт ASTER Bridge не установлен. Сначала установи его в музыкальной мастерской.");

            var directory = Path.GetDirectoryName(scriptPath)
                ?? throw new InvalidOperationException("Не удалось определить папку ASTER Bridge.");
            Directory.CreateDirectory(directory);

            var commandId = Guid.NewGuid().ToString("N");
            var commandPath = Path.Combine(directory, "aster_command.json");
            pendingTemporaryPath = commandPath + "." + commandId + ".tmp";
            var resultPath = Path.Combine(directory, "aster_result.json");
            var payload = JsonSerializer.Serialize(new { id = commandId, action, parameters });
            await File.WriteAllTextAsync(pendingTemporaryPath, payload, new UTF8Encoding(false), cancellationToken);
            File.Move(pendingTemporaryPath, commandPath, overwrite: true);
            pendingTemporaryPath = null;

            var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(8));
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (File.Exists(resultPath))
                {
                    try
                    {
                        var json = await File.ReadAllTextAsync(resultPath, cancellationToken);
                        if (TryParseBridgeResult(json, commandId, out var result))
                            return result;
                    }
                    catch (IOException)
                    {
                        // FL Studio may be replacing the result file atomically.
                    }
                    catch (JsonException)
                    {
                        // Ignore a partial or stale result and continue waiting for this command ID.
                    }
                }
                await Task.Delay(100, cancellationToken);
            }

            return new FlStudioCommandResult(
                commandId, false, false,
                "FL Studio не вернула подтверждение за отведённое время. Проверь, что программа запущена и скрипт ASTER выбран в MIDI Settings.");
        }
        finally
        {
            try
            {
                if (pendingTemporaryPath is not null && File.Exists(pendingTemporaryPath))
                    File.Delete(pendingTemporaryPath);
            }
            catch (Exception cleanupError)
            {
                WorkspaceActivityLog.Write("FL_STUDIO", "Не удалось удалить временный файл команды: " + cleanupError.Message);
            }
            finally
            {
                BridgeCommandGate.Release();
            }
        }
    }

    public static bool TryParseBridgeResult(
        string json,
        string expectedCommandId,
        out FlStudioCommandResult result)
    {
        result = new FlStudioCommandResult(expectedCommandId, false, false, "");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("id", out var idElement) ||
                idElement.ValueKind != JsonValueKind.String ||
                !string.Equals(idElement.GetString(), expectedCommandId, StringComparison.Ordinal))
                return false;

            var succeeded = root.TryGetProperty("ok", out var okElement) &&
                okElement.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                okElement.GetBoolean();
            var message = root.TryGetProperty("message", out var messageElement) &&
                messageElement.ValueKind == JsonValueKind.String
                    ? messageElement.GetString() ?? ""
                    : "FL Studio вернула ответ без описания результата.";
            result = new FlStudioCommandResult(expectedCommandId, true, succeeded, message);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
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
# ASTER command bridge for FL Studio MIDI scripting.
# Select "ASTER AI Music Bridge (user)" in MIDI Settings > Controller type.

import os
import json
import time
import mixer
import transport
import channels
import patterns
import arrangement
import ui
import plugins

_BRIDGE_DIR = os.path.dirname(os.path.abspath(__file__))
_COMMAND_FILE = os.path.join(_BRIDGE_DIR, "aster_command.json")
_RESULT_FILE = os.path.join(_BRIDGE_DIR, "aster_result.json")
_LAST_POLL = 0.0

def _write_result(command_id, ok, message):
    try:
        temporary = _RESULT_FILE + ".tmp"
        with open(temporary, "w", encoding="utf-8") as result_file:
            json.dump({"id": command_id, "ok": bool(ok), "message": str(message)}, result_file)
        os.replace(temporary, _RESULT_FILE)
    except:
        pass

def _process_command():
    global _LAST_POLL
    now = time.time()
    if now - _LAST_POLL < 0.20:
        return
    _LAST_POLL = now

    if not os.path.isfile(_COMMAND_FILE):
        return

    command_id = ""
    try:
        with open(_COMMAND_FILE, "r", encoding="utf-8") as command_file:
            command = json.load(command_file)
        os.remove(_COMMAND_FILE)
        command_id = str(command.get("id", ""))
        action = str(command.get("action", ""))
        params = command.get("parameters") or {}

        if action == "play":
            transport.start()
            if not transport.isPlaying():
                raise RuntimeError("FL Studio не подтвердила запуск воспроизведения.")
            message = "Воспроизведение запущено и подтверждено состоянием Transport."
        elif action == "stop":
            transport.stop()
            if transport.isPlaying():
                raise RuntimeError("FL Studio всё ещё сообщает, что воспроизведение активно.")
            message = "Воспроизведение остановлено и подтверждено состоянием Transport."
        elif action == "set_tempo":
            tempo = float(params.get("tempo", 120))
            if tempo < 20 or tempo > 300:
                raise ValueError("Темп должен быть от 20 до 300 BPM.")
            mixer.setCurrentTempo(tempo)
            actual_tempo = float(mixer.getCurrentTempo())
            if abs(actual_tempo - tempo) > 0.05:
                raise RuntimeError("FL Studio вернула другой темп: " + str(actual_tempo) + " BPM.")
            message = "Темп установлен и прочитан обратно: " + str(actual_tempo) + " BPM."
        elif action == "read_status":
            tempo = float(mixer.getCurrentTempo())
            playing = bool(transport.isPlaying())
            pattern = int(patterns.patternNumber())
            channel_count = int(channels.channelCount())
            selected_index = int(channels.selectedChannel(1))
            selected_name = "не выбран"
            selected_plugin = "не определён"
            if selected_index >= 0:
                selected_name = str(channels.getChannelName(selected_index))
                try:
                    selected_plugin = str(plugins.getPluginName(selected_index))
                except:
                    selected_plugin = "плагин не определён для этого типа канала"
            message = ("Состояние FL Studio: темп " + str(tempo) + " BPM; воспроизведение: " +
                ("идёт" if playing else "остановлено") + "; паттерн " + str(pattern) +
                "; каналов " + str(channel_count) + "; выбранный канал: " + selected_name +
                "; инструмент: " + selected_plugin + ".")
        elif action == "open_plugin_picker":
            ui.showPicker(0, 0)
            message = "Открыт выбор инструментов. Выбери плагин в FL Studio."
        elif action == "set_channel_volume":
            channel_index = channels.selectedChannel(1)
            if channel_index < 0:
                raise ValueError("Сначала выбери канал в Channel Rack.")
            volume = float(params.get("volume", 0.8))
            if volume < 0.0 or volume > 1.0:
                raise ValueError("Громкость канала должна быть от 0 до 100 процентов.")
            channels.setChannelVolume(channel_index, volume)
            actual_volume = float(channels.getChannelVolume(channel_index))
            if abs(actual_volume - volume) > 0.01:
                raise RuntimeError("FL Studio не подтвердила установленную громкость.")
            message = "Громкость канала " + str(channels.getChannelName(channel_index)) + " установлена и проверена: " + str(round(actual_volume * 100)) + "%."
        elif action == "set_channel_pan":
            channel_index = channels.selectedChannel(1)
            if channel_index < 0:
                raise ValueError("Сначала выбери канал в Channel Rack.")
            pan = float(params.get("pan", 0.0))
            if pan < -1.0 or pan > 1.0:
                raise ValueError("Панорама должна быть от -100 до +100 процентов.")
            channels.setChannelPan(channel_index, pan)
            actual_pan = float(channels.getChannelPan(channel_index))
            if abs(actual_pan - pan) > 0.01:
                raise RuntimeError("FL Studio не подтвердила установленную панораму.")
            message = "Панорама канала " + str(channels.getChannelName(channel_index)) + " установлена и проверена: " + str(round(actual_pan * 100)) + "%."
        elif action == "set_channel_mute":
            channel_index = channels.selectedChannel(1)
            if channel_index < 0:
                raise ValueError("Сначала выбери канал в Channel Rack.")
            muted = bool(params.get("muted", True))
            channels.muteChannel(channel_index, 1 if muted else 0)
            actual_muted = bool(channels.isChannelMuted(channel_index))
            if actual_muted != muted:
                raise RuntimeError("FL Studio не подтвердила состояние Mute выбранного канала.")
            message = ("Канал заглушён и проверен: " if muted else "Звук канала включён и проверен: ") + str(channels.getChannelName(channel_index)) + "."
        elif action == "add_steps":
            channel_index = channels.selectedChannel(1)
            if channel_index < 0:
                raise ValueError("Сначала выбери канал в Channel Rack.")
            steps = params.get("steps", [0, 4, 8, 12])
            if not isinstance(steps, list) or len(steps) > 64:
                raise ValueError("Некорректный список шагов.")
            added = 0
            for step in steps:
                step_index = int(step)
                if step_index < 0 or step_index > 63:
                    raise ValueError("Номер шага должен быть от 0 до 63.")
                channels.setGridBit(channel_index, step_index, 1)
                if int(channels.getGridBit(channel_index, step_index)) != 1:
                    raise RuntimeError("FL Studio не подтвердила шаг " + str(step_index + 1) + ".")
                added += 1
            message = "Добавлено и проверено шагов в выбранном канале: " + str(added) + "."
        elif action == "add_notes":
            channel_index = channels.selectedChannel(1)
            if channel_index < 0:
                raise ValueError("Сначала выбери инструментальный канал в Channel Rack.")
            notes = params.get("notes", [])
            if not isinstance(notes, list) or len(notes) < 1 or len(notes) > 64:
                raise ValueError("Партия должна содержать от 1 до 64 нот.")
            pattern_index = patterns.patternNumber()
            for note in notes:
                step_index = int(note.get("step", -1))
                pitch = int(note.get("pitch", -1))
                velocity = int(note.get("velocity", 100))
                if step_index < 0 or step_index > 63 or pitch < 0 or pitch > 127 or velocity < 1 or velocity > 127:
                    raise ValueError("Нота содержит недопустимый шаг, высоту или velocity.")
                channels.setGridBit(channel_index, step_index, 1)
                channels.setStepParameterByIndex(channel_index, pattern_index, step_index, 0, pitch)
                channels.setStepParameterByIndex(channel_index, pattern_index, step_index, 1, velocity)
                if int(channels.getGridBit(channel_index, step_index)) != 1:
                    raise RuntimeError("FL Studio не подтвердила MIDI-шаг " + str(step_index + 1) + ".")
            message = "MIDI-шаги записаны; наличие каждого шага подтверждено Channel Rack. Высота и velocity заданы выбранными параметрами."
        elif action == "add_marker":
            marker_name = str(params.get("name", "ASTER marker"))[:64]
            tick = int(params.get("tick", 0))
            if tick < 0:
                raise ValueError("Позиция маркера не может быть отрицательной.")
            arrangement.addAutoTimeMarker(tick, marker_name)
            message = "Маркер аранжировки добавлен: " + marker_name
        elif action == "add_marker_here":
            marker_name = str(params.get("name", "ASTER marker"))[:64]
            tick = int(arrangement.currentTime(0))
            arrangement.addAutoTimeMarker(tick, marker_name)
            message = "Маркер аранжировки добавлен в текущей позиции: " + marker_name
        else:
            raise ValueError("Команда ASTER не поддерживается: " + action)

        ui.setHintMsg("ASTER: " + message)
        _write_result(command_id, True, message)
    except Exception as error:
        _write_result(command_id, False, str(error))

def OnInit():
    print("ASTER FL Studio Bridge: connected")
    _write_result("bridge", True, "ASTER Bridge подключён.")

def OnDeInit():
    print("ASTER FL Studio Bridge: stopped")

def OnIdle():
    _process_command()
""";
}
