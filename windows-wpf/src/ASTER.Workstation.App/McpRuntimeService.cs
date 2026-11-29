using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ASTER.Workstation.App;

internal static class McpRuntimeService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    private static readonly ConcurrentDictionary<string, ToolCatalogCacheEntry> ToolCatalogCache = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim ToolCatalogRefreshGate = new(1, 1);
    private static readonly TimeSpan ToolCatalogCacheLifetime = TimeSpan.FromMinutes(2);
    private const int MaxCachedToolCatalogs = 128;

    private sealed record ToolCatalogCacheEntry(DateTime ExpiresUtc, IReadOnlyList<JsonObject> Tools);

    public static async Task<string> SendWithToolsAsync(
        string endpoint,
        string model,
        List<(string Role, string Content)> history,
        IReadOnlyList<McpServerEntry> configuredServers,
        Func<string, string, Task<bool>> approveToolCall,
        CancellationToken cancellationToken = default,
        Func<AsterTaskActionEvent, Task>? onActionEvent = null)
    {
        await using var httpSessions = new McpHttpSessionPool();
        var servers = configuredServers.Where(x => x.Enabled).ToList();
        var tools = new List<(McpServerEntry Server, JsonObject Tool)>();
        foreach (var server in servers)
        {
            var listed = await ListToolsAsync(server, httpSessions, cancellationToken);
            foreach (var tool in listed)
            {
                var sourceName = tool["name"]?.GetValue<string>() ?? "tool";
                var exposed = (JsonObject)tool.DeepClone();
                exposed["name"] = SafeName(server.Name) + "__" + SafeName(sourceName);
                tools.Add((server, exposed));
            }
        }

        tools = SelectRelevantTools(history, tools);

        var messages = new JsonArray();
        foreach (var item in history)
            messages.Add(new JsonObject { ["role"] = item.Role, ["content"] = item.Content });

        var toolDefinitions = new JsonArray();
        foreach (var item in tools)
        {
            var parameters = item.Tool["inputSchema"]?.DeepClone() as JsonObject
                ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
            toolDefinitions.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = item.Tool["name"]?.GetValue<string>(),
                    ["description"] = item.Tool["description"]?.GetValue<string>() ?? "MCP tool",
                    ["parameters"] = parameters
                }
            });
        }

        var api = endpoint.TrimEnd('/');
        if (!api.EndsWith("/api/chat", StringComparison.OrdinalIgnoreCase))
            api += api.EndsWith("/api", StringComparison.OrdinalIgnoreCase) ? "/chat" : "/api/chat";

        for (var turn = 0; turn < 5; turn++)
        {
            var payload = new JsonObject
            {
                ["model"] = model,
                ["messages"] = messages.DeepClone(),
                ["stream"] = false
            };
            if (toolDefinitions.Count > 0) payload["tools"] = toolDefinitions.DeepClone();

            using var response = await Http.PostAsync(api,
                new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"), cancellationToken);
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Ollama вернула HTTP {(int)response.StatusCode}: {responseText}");
            var root = JsonNode.Parse(responseText) ?? throw new InvalidOperationException("Пустой ответ Ollama.");
            var message = root["message"] as JsonObject ?? throw new InvalidOperationException("Ollama не вернула объект message.");
            var calls = message["tool_calls"] as JsonArray;
            if (calls is null || calls.Count == 0)
                return message["content"]?.GetValue<string>() ?? "Модель вернула пустой ответ.";

            messages.Add(message.DeepClone());
            foreach (var call in calls)
            {
                var function = call?["function"] as JsonObject;
                var name = function?["name"]?.GetValue<string>() ?? "";
                var arguments = function?["arguments"]?.DeepClone() as JsonObject ?? new JsonObject();
                var match = tools.FirstOrDefault(x => string.Equals(x.Tool["name"]?.GetValue<string>(), name, StringComparison.Ordinal));
                if (match.Server is null)
                {
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_name"] = name, ["content"] = "[ASTER_TOOL_STATUS: UNVERIFIED] Ошибка: неизвестный инструмент." });
                    await NotifyActionAsync(onActionEvent, new AsterTaskActionEvent(name, "UNVERIFIED", "Инструмент не найден; выполнение не подтверждено."));
                    continue;
                }

                var display = match.Server.Name + " → " + (match.Tool["name"]?.GetValue<string>() ?? name);
                var argsText = arguments.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                if (!await approveToolCall(display, argsText))
                {
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_name"] = name, ["content"] = "[ASTER_TOOL_STATUS: NOT_EXECUTED] Пользователь отклонил выполнение инструмента. Действие не выполнялось." });
                    await NotifyActionAsync(onActionEvent, new AsterTaskActionEvent(display, "NOT_EXECUTED", "Пользователь не разрешил выполнение; действие не выполнялось."));
                    continue;
                }

                try
                {
                    var originalToolName = match.Tool["name"]?.GetValue<string>() ?? "";
                    var prefix = SafeName(match.Server.Name) + "__";
                    if (originalToolName.StartsWith(prefix, StringComparison.Ordinal))
                        originalToolName = originalToolName[prefix.Length..];
                    string result;
                    try
                    {
                        result = await CallToolAsync(match.Server, originalToolName, arguments, httpSessions, cancellationToken);
                    }
                    catch (Exception retryableError) when (
                        !cancellationToken.IsCancellationRequested &&
                        AsterTaskExecutionService.IsSafeToRetryReadOnlyTool(originalToolName) &&
                        IsTransientTransportError(retryableError))
                    {
                        WorkspaceActivityLog.Write("MCP", $"Повтор безопасного read-only инструмента «{originalToolName}» после временной ошибки.");
                        result = await CallToolAsync(match.Server, originalToolName, arguments, httpSessions, cancellationToken);
                    }
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_name"] = name, ["content"] = result });
                    var actionStatus = ExtractActionStatus(result);
                    var actionSummary = actionStatus == "FAILED"
                        ? "Инструмент вернул ошибку."
                        : actionStatus == "RESPONSE_RECEIVED"
                            ? "Получен ответ инструмента; фактическое изменение ещё требует проверки."
                            : "Результат инструмента не подтверждает успешное изменение.";
                    await NotifyActionAsync(onActionEvent, new AsterTaskActionEvent(display, actionStatus, actionSummary));
                }
                catch (Exception ex)
                {
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_name"] = name, ["content"] = "[ASTER_TOOL_STATUS: FAILED] Ошибка MCP: " + ex.Message });
                    await NotifyActionAsync(onActionEvent, new AsterTaskActionEvent(display, "FAILED", "Инструмент завершился ошибкой: " + ex.Message));
                }
            }
        }

        throw new InvalidOperationException("Превышен лимит последовательных вызовов инструментов (5).");
    }

    public static async Task<IReadOnlyList<JsonObject>> ListToolsAsync(McpServerEntry server, CancellationToken cancellationToken = default)
    {
        await using var httpSessions = new McpHttpSessionPool();
        return await ListToolsAsync(server, httpSessions, cancellationToken);
    }

    private static async Task<IReadOnlyList<JsonObject>> ListToolsAsync(
        McpServerEntry server, McpHttpSessionPool httpSessions, CancellationToken cancellationToken)
    {
        var cacheKey = BuildToolCatalogCacheKey(server);
        if (ToolCatalogCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresUtc > DateTime.UtcNow)
            return CloneTools(cached.Tools);

        await ToolCatalogRefreshGate.WaitAsync(cancellationToken);
        try
        {
            if (ToolCatalogCache.TryGetValue(cacheKey, out cached) && cached.ExpiresUtc > DateTime.UtcNow)
                return CloneTools(cached.Tools);

            var tools = await FetchToolsUncachedAsync(server, httpSessions, cancellationToken);
            if (ToolCatalogCache.Count >= MaxCachedToolCatalogs)
            {
                foreach (var key in ToolCatalogCache.Where(x => x.Value.ExpiresUtc <= DateTime.UtcNow).Select(x => x.Key).ToArray())
                    ToolCatalogCache.TryRemove(key, out _);
                if (ToolCatalogCache.Count >= MaxCachedToolCatalogs)
                    ToolCatalogCache.Clear();
            }
            ToolCatalogCache[cacheKey] = new ToolCatalogCacheEntry(DateTime.UtcNow.Add(ToolCatalogCacheLifetime), CloneTools(tools));
            return CloneTools(tools);
        }
        finally
        {
            ToolCatalogRefreshGate.Release();
        }
    }

    private static async Task<IReadOnlyList<JsonObject>> FetchToolsUncachedAsync(
        McpServerEntry server, McpHttpSessionPool httpSessions, CancellationToken cancellationToken)
    {
        if (string.Equals(server.TransportType, "streamable-http", StringComparison.OrdinalIgnoreCase))
        {
            var http = await httpSessions.GetOrCreateAsync(server, cancellationToken);
            var httpResult = await http.RequestAsync("tools/list", new JsonObject(), cancellationToken);
            var httpList = httpResult["tools"] as JsonArray ?? new JsonArray();
            return httpList.OfType<JsonObject>().Select(x => (JsonObject)x.DeepClone()).ToList();
        }
        await using var session = await McpSession.StartAsync(server, cancellationToken);
        var result = await session.RequestAsync("tools/list", new JsonObject(), cancellationToken);
        var list = result["tools"] as JsonArray ?? new JsonArray();
        return list.OfType<JsonObject>().Select(x => (JsonObject)x.DeepClone()).ToList();
    }

    private static IReadOnlyList<JsonObject> CloneTools(IEnumerable<JsonObject> tools) =>
        tools.Select(tool => (JsonObject)tool.DeepClone()).ToArray();

    private static string BuildToolCatalogCacheKey(McpServerEntry server) =>
        string.Join("|", server.Name ?? "", server.Endpoint ?? "", server.TransportType ?? "",
            server.Command ?? "", server.Arguments ?? "", server.EnvironmentVariables ?? "");

    private static async Task<string> CallToolAsync(
        McpServerEntry server, string toolName, JsonObject arguments,
        McpHttpSessionPool httpSessions, CancellationToken cancellationToken)
    {
        if (string.Equals(server.TransportType, "streamable-http", StringComparison.OrdinalIgnoreCase))
        {
            var http = await httpSessions.GetOrCreateAsync(server, cancellationToken);
            var httpResult = await http.RequestAsync("tools/call", new JsonObject
            {
                ["name"] = toolName,
                ["arguments"] = arguments.DeepClone()
            }, cancellationToken);
            return FormatToolResult(httpResult);
        }
        await using var session = await McpSession.StartAsync(server, cancellationToken);
        var result = await session.RequestAsync("tools/call", new JsonObject
        {
            ["name"] = toolName,
            ["arguments"] = arguments.DeepClone()
        }, cancellationToken);
        return FormatToolResult(result);
    }

    private static List<(McpServerEntry Server, JsonObject Tool)> SelectRelevantTools(
        IReadOnlyList<(string Role, string Content)> history,
        List<(McpServerEntry Server, JsonObject Tool)> availableTools)
    {
        var userMessages = history
            .Where(x => string.Equals(x.Role, "user", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Content)
            .ToList();
        var request = userMessages.LastOrDefault() ?? "";
        var isShortFollowUp = AsterIntentAnalyzer.IsShortFollowUp(request);
        if (isShortFollowUp && userMessages.Count > 1)
        {
            var priorRequest = userMessages.Take(userMessages.Count - 1)
                .LastOrDefault(x => System.Text.RegularExpressions.Regex.Matches(x, @"[\p{L}\p{N}]{2,}").Count >= 4);
            if (!string.IsNullOrWhiteSpace(priorRequest))
                request = priorRequest + " " + request;
        }

        var terms = System.Text.RegularExpressions.Regex.Matches(request.ToLowerInvariant(), @"[\p{L}\p{N}]{3,}")
            .Select(x => x.Value)
            .Where(x => !ToolStopWords.Contains(x))
            .Distinct()
            .ToArray();
        if (terms.Length == 0 || availableTools.Count == 0) return new();

        var expanded = new HashSet<string>(terms, StringComparer.OrdinalIgnoreCase);
        foreach (var term in terms)
        {
            foreach (var pair in ToolAliases)
            {
                if (term.Contains(pair.Key, StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.Contains(term, StringComparison.OrdinalIgnoreCase))
                    foreach (var alias in pair.Value) expanded.Add(alias);
            }
        }

        return availableTools
            .Select(item => new
            {
                Item = item,
                Score = AsterToolRelevance.Score(
                    request,
                    item.Tool["name"]?.GetValue<string>() ?? "",
                    item.Tool["description"]?.GetValue<string>() ?? "",
                    item.Tool["inputSchema"]?.ToJsonString() ?? "")
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Tool["name"]?.GetValue<string>(), StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .Select(x => x.Item)
            .ToList();
    }

    private static readonly HashSet<string> ToolStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "это", "как", "что", "для", "или", "при", "над", "под", "про", "мне",
        "меня", "можно", "нужно", "надо", "сделай", "сделать", "пожалуйста",
        "покажи", "скажи", "помоги", "хочу", "могу", "этот", "эта", "эти",
        "давай", "продолжай", "продолжим", "дальше", "верно", "хорошо", "ок"
    };

    private static readonly Dictionary<string, string[]> ToolAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["останов"] = new[] { "stop", "halt", "transport" },
        ["запуст"] = new[] { "play", "start", "transport", "run" },
        ["воспроизвед"] = new[] { "playback", "transport", "play" },
        ["темп"] = new[] { "tempo", "bpm" },
        ["громк"] = new[] { "volume", "gain", "level" },
        ["громкост"] = new[] { "volume", "gain", "level" },
        ["плагин"] = new[] { "plugin", "instrument", "vst" },
        ["инструмент"] = new[] { "instrument", "plugin", "vst" },
        ["миди"] = new[] { "midi", "note", "pattern", "sequence" },
        ["созда"] = new[] { "create", "add", "new", "insert" },
        ["добав"] = new[] { "add", "create", "insert" },
        ["удал"] = new[] { "delete", "remove" },
        ["список"] = new[] { "list", "get", "enumerate" },
        ["проект"] = new[] { "project", "workspace", "file" },
        ["файл"] = new[] { "file", "read", "write" },
        ["сцен"] = new[] { "scene", "unity", "gameobject" },
        ["объект"] = new[] { "object", "gameobject", "entity" },
        ["открой"] = new[] { "open", "launch", "get", "list" },
        ["сохрани"] = new[] { "save", "write", "export" },
        ["прочитай"] = new[] { "read", "get", "fetch" },
        ["проверь"] = new[] { "check", "inspect", "validate", "status" },
        ["найди"] = new[] { "search", "find", "list" },
        ["измени"] = new[] { "update", "set", "edit" },
        ["переключ"] = new[] { "switch", "select", "set" },
        ["экспорт"] = new[] { "export", "render", "save" },
        ["импорт"] = new[] { "import", "load" },
        ["загрузи"] = new[] { "upload", "load", "open" },
        ["запиши"] = new[] { "write", "save", "record" },
        ["получи"] = new[] { "get", "fetch", "read" }
    };

    private static bool IsTransientTransportError(Exception exception) =>
        exception is HttpRequestException or TimeoutException or IOException or TaskCanceledException;

    private static async Task NotifyActionAsync(
        Func<AsterTaskActionEvent, Task>? callback,
        AsterTaskActionEvent action)
    {
        if (callback is null) return;
        try { await callback(action); }
        catch (Exception ex)
        {
            WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось записать событие инструмента: " + ex.Message);
        }
    }

    private static string ExtractActionStatus(string result)
    {
        if (result.Contains("[ASTER_TOOL_STATUS: FAILED]", StringComparison.OrdinalIgnoreCase)) return "FAILED";
        if (result.Contains("[ASTER_TOOL_STATUS: NOT_EXECUTED]", StringComparison.OrdinalIgnoreCase)) return "NOT_EXECUTED";
        if (result.Contains("[ASTER_TOOL_STATUS: RESPONSE_RECEIVED]", StringComparison.OrdinalIgnoreCase)) return "RESPONSE_RECEIVED";
        return "UNVERIFIED";
    }

    private static string FormatToolResult(JsonObject result)
    {
        var isError = result["isError"]?.GetValue<bool>() == true;
        var content = result["content"] as JsonArray;
        var textParts = content?.OfType<JsonObject>()
            .Where(x => string.Equals(x["type"]?.GetValue<string>(), "text", StringComparison.OrdinalIgnoreCase))
            .Select(x => x["text"]?.GetValue<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToArray() ?? Array.Empty<string>();
        var hasPayload = textParts.Length > 0 || result["structuredContent"] is not null;
        var status = AsterActionVerification.Classify(isError, hasPayload);
        var details = textParts.Length > 0
            ? string.Join(Environment.NewLine, textParts)
            : result["structuredContent"]?.ToJsonString()
                ?? result.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        if (result["structuredContent"] is JsonNode structured && textParts.Length > 0)
            details += Environment.NewLine + "Структурированные данные: " + structured.ToJsonString();

        return AsterActionVerification.FormatForModel(status, details);
    }

    private sealed class McpHttpSessionPool : IAsyncDisposable
    {
        private readonly Dictionary<McpServerEntry, McpStreamableHttpClient> _sessions = new();

        public async Task<McpStreamableHttpClient> GetOrCreateAsync(
            McpServerEntry server, CancellationToken cancellationToken)
        {
            if (_sessions.TryGetValue(server, out var existing)) return existing;

            var session = new McpStreamableHttpClient(server.Endpoint);
            try
            {
                await session.InitializeAsync(cancellationToken);
                _sessions.Add(server, session);
                return session;
            }
            catch
            {
                await session.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var session in _sessions.Values)
                await session.DisposeAsync();
            _sessions.Clear();
        }
    }

    private static string SafeName(string value)
    {
        var cleaned = new string(value.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "mcp" : cleaned;
    }

    private sealed class McpSession : IAsyncDisposable
    {
        private readonly Process _process;
        private int _id;

        private McpSession(Process process) => _process = process;

        public static async Task<McpSession> StartAsync(McpServerEntry server, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(server.Command))
                throw new InvalidOperationException("Не указана команда запуска MCP-сервера.");

            var start = new ProcessStartInfo
            {
                FileName = server.Command,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in SplitArguments(server.Arguments)) start.ArgumentList.Add(arg);
            foreach (var line in (server.EnvironmentVariables ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = line.IndexOf('=');
                if (separator > 0)
                {
                    var variableName = line[..separator].Trim();
                    var variableValue = line[(separator + 1)..].Trim();
                    const string credentialPrefix = "@ASTER_CREDENTIAL:";
                    if (variableValue.StartsWith(credentialPrefix, StringComparison.Ordinal))
                    {
                        var target = variableValue[credentialPrefix.Length..];
                        if (!McpSecretStore.TryRead(target, out variableValue))
                            throw new InvalidOperationException($"Не найден секрет Windows Credential Manager для переменной {variableName}. Открой настройки MCP и сохрани секрет повторно.");
                    }
                    start.Environment[variableName] = variableValue;
                }
            }

            var process = new Process { StartInfo = start };
            if (!process.Start()) throw new InvalidOperationException("Не удалось запустить MCP-процесс.");
            var session = new McpSession(process);
            try
            {
                await session.RequestAsync("initialize", new JsonObject
                {
                    ["protocolVersion"] = "2025-11-25",
                    ["capabilities"] = new JsonObject(),
                    ["clientInfo"] = new JsonObject { ["name"] = "ASTER", ["version"] = "0.5" }
                }, cancellationToken);
                await session.NotifyAsync("notifications/initialized", new JsonObject(), cancellationToken);
                return session;
            }
            catch
            {
                await session.DisposeAsync();
                throw;
            }
        }

        public async Task<JsonObject> RequestAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
        {
            var id = Interlocked.Increment(ref _id);
            var request = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters
            };
            await _process.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), cancellationToken);
            await _process.StandardInput.FlushAsync(cancellationToken);

            while (true)
            {
                var line = await _process.StandardOutput.ReadLineAsync(cancellationToken)
                    ?? throw new InvalidOperationException("MCP-сервер завершил работу без ответа.");
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonObject? response;
                try { response = JsonNode.Parse(line) as JsonObject; }
                catch { continue; }
                if (response?["id"]?.GetValue<int>() != id) continue;
                if (response["error"] is JsonObject error)
                    throw new InvalidOperationException(error["message"]?.GetValue<string>() ?? "Неизвестная ошибка MCP.");
                return response["result"] as JsonObject ?? new JsonObject();
            }
        }

        private async Task NotifyAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
        {
            var notification = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = method,
                ["params"] = parameters
            };
            await _process.StandardInput.WriteLineAsync(notification.ToJsonString().AsMemory(), cancellationToken);
            await _process.StandardInput.FlushAsync(cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            }
            catch { }
            _process.Dispose();
            return ValueTask.CompletedTask;
        }

        private static IEnumerable<string> SplitArguments(string commandLine)
        {
            var current = new StringBuilder();
            var quoted = false;
            foreach (var c in commandLine ?? "")
            {
                if (c == '"') { quoted = !quoted; continue; }
                if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (current.Length > 0) { yield return current.ToString(); current.Clear(); }
                }
                else current.Append(c);
            }
            if (current.Length > 0) yield return current.ToString();
        }
    }
}
