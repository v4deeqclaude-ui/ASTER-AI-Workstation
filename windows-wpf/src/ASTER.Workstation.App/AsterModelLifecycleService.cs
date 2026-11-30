using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ASTER.Workstation.App;

public sealed record AsterOllamaModelState(
    string Name,
    bool IsInstalled,
    bool? IsLoaded,
    long LoadedSizeBytes,
    DateTimeOffset? ExpiresAt,
    string Description);

public sealed record AsterOllamaModelSnapshot(
    bool IsReachable,
    bool RunningStateKnown,
    IReadOnlyList<AsterOllamaModelState> Models,
    string? Warning);

/// <summary>
/// Tracks models loaded by ASTER itself and unloads only the previous ASTER-managed
/// chat model when the next chat request selects a different model. Call
/// PrepareModelRequestAsync only while holding the process-wide model request slot.
/// Ollama's /api/ps does not expose whether an arbitrary externally loaded model is
/// actively generating, so externally loaded models are never unloaded here.
/// </summary>
public sealed class AsterModelLifecycleService
{
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private readonly Dictionary<string, string> _lastManagedModelByEndpoint =
        new(StringComparer.OrdinalIgnoreCase);

    public static AsterModelLifecycleService Shared { get; } = new(
        new HttpClient { Timeout = TimeSpan.FromSeconds(30) });

    public AsterModelLifecycleService(HttpClient httpClient)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<AsterOllamaModelSnapshot> GetSnapshotAsync(
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        var baseUri = NormalizeEndpoint(endpoint);
        try
        {
            var installed = await GetInstalledNamesAsync(baseUri, cancellationToken);
            try
            {
                var running = await GetRunningModelsAsync(baseUri, cancellationToken);
                var states = installed
                    .Union(running.Keys, StringComparer.OrdinalIgnoreCase)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .Select(name =>
                    {
                        var isInstalled = installed.Contains(name, StringComparer.OrdinalIgnoreCase);
                        var loaded = running.TryGetValue(name, out var item);
                        return new AsterOllamaModelState(
                            name,
                            isInstalled,
                            loaded,
                            item?.SizeBytes ?? 0,
                            item?.ExpiresAt,
                            !isInstalled ? "Загружена в память, но отсутствует в каталоге установленных моделей."
                                : loaded ? "Установлена и загружена в память Ollama."
                                : "Установлена, но сейчас не загружена в память.");
                    }).ToArray();
                return new AsterOllamaModelSnapshot(true, true, states, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                var states = installed
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .Select(name => new AsterOllamaModelState(
                        name, true, null, 0, null,
                        "Модель установлена; состояние загрузки неизвестно из-за ошибки /api/ps."))
                    .ToArray();
                return new AsterOllamaModelSnapshot(
                    true, false, states,
                    "Не удалось получить достоверный список загруженных моделей: " + ex.Message);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return new AsterOllamaModelSnapshot(
                false, false, Array.Empty<AsterOllamaModelState>(),
                "Не удалось получить каталог моделей Ollama: " + ex.Message);
        }
    }

    /// <summary>
    /// Unloads the previous model loaded by ASTER, if the selected model changed.
    /// Must be called while AsterResourceIntelligenceService's model slot is held.
    /// </summary>
    public async Task PrepareModelRequestAsync(
        string endpoint,
        string targetModel,
        CancellationToken cancellationToken = default,
        bool allowAutomaticUnload = false)
    {
        if (string.IsNullOrWhiteSpace(targetModel))
            throw new ArgumentException("Не указана целевая модель.", nameof(targetModel));

        var baseUri = NormalizeEndpoint(endpoint);
        var endpointKey = baseUri.AbsoluteUri.TrimEnd('/');
        await _stateGate.WaitAsync(cancellationToken);
        try
        {
            if (!allowAutomaticUnload)
            {
                _lastManagedModelByEndpoint.Remove(endpointKey);
                return;
            }

            if (!_lastManagedModelByEndpoint.TryGetValue(endpointKey, out var previousModel) ||
                string.Equals(previousModel, targetModel.Trim(), StringComparison.OrdinalIgnoreCase))
                return;

            await UnloadAndVerifyAsync(baseUri, previousModel, cancellationToken);
            _lastManagedModelByEndpoint.Remove(endpointKey);
            WorkspaceActivityLog.Write(
                "MODEL_LIFECYCLE",
                $"Предыдущая модель ASTER выгружена после завершения её запроса: {previousModel}.");
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public void RecordSuccessfulUse(string endpoint, string model, bool trackForAutomaticUnload = false)
    {
        var baseUri = NormalizeEndpoint(endpoint);
        var endpointKey = baseUri.AbsoluteUri.TrimEnd('/');
        _stateGate.Wait();
        try
        {
            if (trackForAutomaticUnload && !string.IsNullOrWhiteSpace(model))
                _lastManagedModelByEndpoint[endpointKey] = model.Trim();
            else
                _lastManagedModelByEndpoint.Remove(endpointKey);
        }
        finally { _stateGate.Release(); }
    }

    private async Task<HashSet<string>> GetInstalledNamesAsync(
        Uri baseUri,
        CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(new Uri(baseUri, "api/tags"), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama /api/tags ({(int)response.StatusCode}): {body}");
        using var document = JsonDocument.Parse(body);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (document.RootElement.TryGetProperty("models", out var models) &&
            models.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in models.EnumerateArray())
                if (item.TryGetProperty("name", out var name) &&
                    name.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(name.GetString()))
                    names.Add(name.GetString()!.Trim());
        }
        return names;
    }

    private async Task<Dictionary<string, RunningModel>> GetRunningModelsAsync(
        Uri baseUri,
        CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(new Uri(baseUri, "api/ps"), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama /api/ps ({(int)response.StatusCode}): {body}");
        using var document = JsonDocument.Parse(body);
        var result = new Dictionary<string, RunningModel>(StringComparer.OrdinalIgnoreCase);
        if (document.RootElement.TryGetProperty("models", out var models) &&
            models.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in models.EnumerateArray())
            {
                var name = ReadString(item, "name") ?? ReadString(item, "model");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var size = item.TryGetProperty("size", out var sizeElement) &&
                    sizeElement.TryGetInt64(out var parsedSize) ? parsedSize : 0;
                DateTimeOffset? expires = null;
                var expiresText = ReadString(item, "expires_at");
                if (DateTimeOffset.TryParse(expiresText, out var parsedExpires)) expires = parsedExpires;
                result[name] = new RunningModel(size, expires);
            }
        }
        return result;
    }

    private async Task UnloadAndVerifyAsync(
        Uri baseUri,
        string model,
        CancellationToken cancellationToken)
    {
        // Only models previously used and recorded by this ASTER process are eligible.
        // Never unload arbitrary models discovered in /api/ps.
        var payload = JsonSerializer.Serialize(new
        {
            model,
            prompt = "",
            stream = false,
            keep_alive = 0
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "api/generate"))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Не удалось выгрузить модель {model}: Ollama ({(int)response.StatusCode}): {body}");

        using (var document = JsonDocument.Parse(body))
        {
            if (!document.RootElement.TryGetProperty("done", out var done) || done.ValueKind != JsonValueKind.True)
                throw new InvalidOperationException($"Ollama не подтвердила завершение выгрузки модели {model}.");
        }

        var remaining = await GetRunningModelsAsync(baseUri, cancellationToken);
        if (remaining.ContainsKey(model))
            throw new InvalidOperationException($"Ollama ответила на выгрузку, но модель {model} всё ещё присутствует в /api/ps. Новая модель не будет запускаться, чтобы не увеличивать нагрузку на RAM.");
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static Uri NormalizeEndpoint(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Неверный адрес Ollama. Используй http://localhost:11434.");
        return uri;
    }

    private sealed record RunningModel(long SizeBytes, DateTimeOffset? ExpiresAt);
}
