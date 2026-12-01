using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ASTER.Workstation.App;

public static class OllamaChatClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public static async Task<List<string>> GetInstalledModelsAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        var baseUri = NormalizeEndpoint(endpoint);
        using var response = await Http.GetAsync(new Uri(baseUri, "api/tags"), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama ({(int)response.StatusCode}): {body}");

        using var document = JsonDocument.Parse(body);
        var models = new List<string>();
        if (document.RootElement.TryGetProperty("models", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
                if (item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                    models.Add(name.GetString() ?? "");
        }
        return models.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
    }

    public static async Task<string> SendAsync(
        string endpoint,
        string model,
        IReadOnlyList<(string Role, string Content)> history,
        CancellationToken cancellationToken = default,
        bool? think = null,
        string keepAlive = "10m",
        int? outputTokenBudget = null,
        bool allowAutomaticModelUnload = false,
        HttpClient? httpClient = null,
        AsterModelLifecycleService? lifecycleService = null)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Не указана локальная модель Ollama.");

        using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        requestTimeout.CancelAfter(TimeSpan.FromMinutes(5));
        var effectiveToken = requestTimeout.Token;
        var baseUri = NormalizeEndpoint(endpoint);
        var httpClientToUse = httpClient ?? Http;
        var lifecycle = lifecycleService ?? AsterModelLifecycleService.Shared;
        var messages = history.Select(item => new
        {
            role = item.Role == "assistant" ? "assistant" : item.Role == "system" ? "system" : "user",
            content = item.Content
        }).ToArray();

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = messages,
            ["stream"] = false,
            ["keep_alive"] = string.IsNullOrWhiteSpace(keepAlive) ? "10m" : keepAlive.Trim()
        };

        if (outputTokenBudget.HasValue)
            payload["options"] = new { num_predict = Math.Clamp(outputTokenBudget.Value, 64, 4096) };

        // Qwen3 defaults to thinking mode. Internal maintenance requests use the fast
        // profile unless the caller explicitly requests deeper reasoning.
        if (model.Contains("qwen3", StringComparison.OrdinalIgnoreCase))
            payload["think"] = think ?? false;
        else if (think.HasValue)
            payload["think"] = think.Value;

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "api/chat"))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        var queueTimer = Stopwatch.StartNew();
        using var modelSlot = await AsterResourceIntelligenceService.AcquireModelSlotAsync(effectiveToken);
        await lifecycle.PrepareModelRequestAsync(
            baseUri.AbsoluteUri, model, effectiveToken, allowAutomaticModelUnload);
        var queueMilliseconds = queueTimer.ElapsedMilliseconds;
        var resourcesBefore = AsterPerformanceManager.GetSnapshot();
        var requestTimer = Stopwatch.StartNew();
        using var response = await httpClientToUse.SendAsync(request, effectiveToken);
        var body = await response.Content.ReadAsStringAsync(effectiveToken);
        var resourcesAfter = AsterPerformanceManager.GetSnapshot();
        if (!response.IsSuccessStatusCode)
        {
            string detail;
            try
            {
                using var error = JsonDocument.Parse(body);
                detail = error.RootElement.TryGetProperty("error", out var value) ? value.GetString() ?? body : body;
            }
            catch { detail = body; }
            throw new InvalidOperationException($"Ollama ({(int)response.StatusCode}): {detail}");
        }

        using var document = JsonDocument.Parse(body);
        if (document.RootElement.TryGetProperty("message", out var message) &&
            message.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.String)
        {
            var answer = content.GetString();
            if (!string.IsNullOrWhiteSpace(answer))
            {
                WritePerformanceMetrics(
                    document.RootElement, model, think, queueMilliseconds,
                    requestTimer.ElapsedMilliseconds, resourcesBefore, resourcesAfter);
                lifecycle.RecordSuccessfulUse(baseUri.AbsoluteUri, model, allowAutomaticModelUnload);
                return answer.Trim();
            }
        }
        throw new InvalidOperationException("Ollama вернул пустой ответ. Проверь выбранную модель.");
    }

    private static void WritePerformanceMetrics(
        JsonElement response,
        string model,
        bool? think,
        long queueMilliseconds,
        long wallMilliseconds,
        AsterPerformanceSnapshot resourcesBefore,
        AsterPerformanceSnapshot resourcesAfter)
    {
        static long ReadLong(JsonElement element, string property) =>
            element.TryGetProperty(property, out var value) && value.TryGetInt64(out var number) ? number : 0;

        var generatedTokens = ReadLong(response, "eval_count");
        var generationNanoseconds = ReadLong(response, "eval_duration");
        var tokensPerSecond = generationNanoseconds > 0
            ? generatedTokens / (generationNanoseconds / 1_000_000_000d)
            : 0d;
        var loadMilliseconds = ReadLong(response, "load_duration") / 1_000_000d;
        var profile = think == true ? "Deep" : think == false ? "Fast" : "ModelDefault";
        var availableRamBeforeGb = resourcesBefore.AvailablePhysicalMemoryBytes / 1024d / 1024d / 1024d;
        var availableRamAfterGb = resourcesAfter.AvailablePhysicalMemoryBytes / 1024d / 1024d / 1024d;
        var totalRamGb = resourcesAfter.TotalPhysicalMemoryBytes / 1024d / 1024d / 1024d;
        var ollamaRamBeforeGb = resourcesBefore.OllamaWorkingSetBytes / 1024d / 1024d / 1024d;
        var ollamaRamAfterGb = resourcesAfter.OllamaWorkingSetBytes / 1024d / 1024d / 1024d;
        var ollamaPrivateRamAfterGb = resourcesAfter.OllamaPrivateMemoryBytes / 1024d / 1024d / 1024d;
        var cpuTimeDeltaMs = Math.Max(0, resourcesAfter.OllamaCpuTimeMilliseconds - resourcesBefore.OllamaCpuTimeMilliseconds);

        WorkspaceActivityLog.Write(
            "OLLAMA_PERFORMANCE",
            $"Модель: {model}; профиль: {profile}; очередь: {queueMilliseconds} мс; " +
            $"запрос: {wallMilliseconds} мс; загрузка модели: {loadMilliseconds:F0} мс; " +
            $"генерация: {generatedTokens} токенов; скорость: {(tokensPerSecond > 0 ? tokensPerSecond.ToString("F2") : "н/д")} ток/с; " +
            $"свободная RAM: {availableRamBeforeGb:F1}→{availableRamAfterGb:F1}/{totalRamGb:F1} ГБ; " +
            $"Ollama working set: {ollamaRamBeforeGb:F1}→{ollamaRamAfterGb:F1} ГБ; " +
            $"private memory: {ollamaPrivateRamAfterGb:F1} ГБ; runner-процессов: {resourcesAfter.OllamaRunnerProcessCount}; " +
            $"загрузка памяти: {resourcesAfter.MemoryLoadPercent}%; CPU time Ollama: +{cpuTimeDeltaMs:F0} мс; " +
            $"процессов Ollama: {resourcesAfter.OllamaProcessCount}.");
    }

    private static Uri NormalizeEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Неверный адрес Ollama. Используй http://localhost:11434.");
        return uri;
    }
}