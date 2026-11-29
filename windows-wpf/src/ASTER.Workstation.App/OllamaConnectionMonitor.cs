using System.Net.Http;
using System.Text.Json;

namespace ASTER.Workstation.App;

public enum OllamaConnectionState
{
    Unknown,
    Checking,
    Available,
    ModelMissing,
    Unavailable,
    ApiError,
    ConfigurationError,
    Starting,
    NotInstalled,
    AutoStartFailed
}

public sealed record OllamaConnectionSnapshot(
    OllamaConnectionState State,
    string Endpoint,
    string Model,
    bool ApiAvailable,
    bool? ModelInstalled,
    DateTime? LastSuccessfulCheck,
    string Message,
    string? LastError)
{
    public bool IsReady => State == OllamaConnectionState.Available;
}

public sealed class OllamaConnectionMonitor : IDisposable
{
    private readonly HttpClient _http;
    public static OllamaConnectionMonitor Shared { get; } = new();

    private readonly object _sync = new();
    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private string _endpoint = "http://localhost:11434";
    private string _model = "qwen3:1.7b";
    private OllamaConnectionSnapshot _current = new(
        OllamaConnectionState.Unknown, "http://localhost:11434", "qwen3:1.7b",
        false, null, null, "Ожидается первая проверка Ollama.", null);

    public event Action<OllamaConnectionSnapshot>? StatusChanged;
    public OllamaConnectionSnapshot Current { get { lock (_sync) return _current; } }

    public OllamaConnectionMonitor(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    }

    public void Start(AiProviderSettings settings)
    {
        lock (_sync)
        {
            _endpoint = settings.OllamaEndpoint;
            _model = settings.OllamaModel;
            if (_loop is { IsCompleted: false }) return;
            _lifetime?.Dispose();
            _lifetime = new CancellationTokenSource();
            _loop = RunAsync(_lifetime.Token);
        }
        WorkspaceActivityLog.Write("OLLAMA_MONITOR", "Фоновый мониторинг Ollama запущен.");
    }

    public void UpdateConfiguration(string endpoint, string model)
    {
        lock (_sync)
        {
            _endpoint = endpoint;
            _model = model;
        }
        WorkspaceActivityLog.Write("OLLAMA_MONITOR", "Обновлена конфигурация локального сервера и модели.");
    }

    public async Task CheckNowAsync(CancellationToken cancellationToken = default)
    {
        await CheckOnceAsync(cancellationToken);
        var snapshot = Current;
        if (snapshot.State != OllamaConnectionState.Unavailable) return;

        string endpoint;
        lock (_sync) endpoint = _endpoint;
        var startResult = await OllamaAutoStarter.TryStartAsync(endpoint, cancellationToken);
        switch (startResult.Status)
        {
            case OllamaAutoStartStatus.Started:
            case OllamaAutoStartStatus.AnotherStartInProgress:
            case OllamaAutoStartStatus.Cooldown:
                Publish(snapshot with { State = OllamaConnectionState.Starting, Message = startResult.Message, LastError = null });
                break;
            case OllamaAutoStartStatus.NotInstalled:
                Publish(snapshot with { State = OllamaConnectionState.NotInstalled, Message = startResult.Message, LastError = startResult.Message });
                break;
            case OllamaAutoStartStatus.Failed:
                Publish(snapshot with { State = OllamaConnectionState.AutoStartFailed, Message = startResult.Message, LastError = startResult.Message });
                break;
            case OllamaAutoStartStatus.AlreadyRunning:
                Publish(snapshot with { Message = startResult.Message });
                break;
            case OllamaAutoStartStatus.NotLocal:
                Publish(snapshot with { Message = snapshot.Message + " " + startResult.Message });
                break;
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await CheckNowAsync(cancellationToken);
                failures = Current.IsReady ? 0 : failures + 1;
                var delay = Current.IsReady
                    ? TimeSpan.FromSeconds(45)
                    : TimeSpan.FromSeconds(Math.Min(30, 5 * Math.Pow(2, Math.Min(failures - 1, 3))));
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                WorkspaceActivityLog.Write("OLLAMA_MONITOR", "Ошибка фоновой проверки: " + ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
            }
        }
    }

    private async Task CheckOnceAsync(CancellationToken cancellationToken)
    {
        await _checkGate.WaitAsync(cancellationToken);
        string endpoint = "";
        string model = "";
        try
        {
            lock (_sync) { endpoint = _endpoint; model = _model; }
            if (!Uri.TryCreate(endpoint.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                Publish(new OllamaConnectionSnapshot(OllamaConnectionState.ConfigurationError,
                    endpoint, model, false, null, Current.LastSuccessfulCheck,
                    "Неверный адрес Ollama. Проверь настройки подключения.", "Некорректный URL"));
                return;
            }

            Publish(new OllamaConnectionSnapshot(OllamaConnectionState.Checking,
                endpoint, model, false, null, Current.LastSuccessfulCheck,
                "Проверяем локальный сервер Ollama…", null));

            using var versionResponse = await _http.GetAsync(new Uri(baseUri, "api/version"), cancellationToken);
            if (!versionResponse.IsSuccessStatusCode)
            {
                Publish(new OllamaConnectionSnapshot(OllamaConnectionState.ApiError,
                    endpoint, model, false, null, Current.LastSuccessfulCheck,
                    "Сервер отвечает, но API Ollama вернул ошибку.", $"HTTP {(int)versionResponse.StatusCode}"));
                return;
            }

            using var tagsResponse = await _http.GetAsync(new Uri(baseUri, "api/tags"), cancellationToken);
            if (!tagsResponse.IsSuccessStatusCode)
            {
                Publish(new OllamaConnectionSnapshot(OllamaConnectionState.ApiError,
                    endpoint, model, false, null, Current.LastSuccessfulCheck,
                    "Ollama доступна, но не удалось получить список моделей.", $"HTTP {(int)tagsResponse.StatusCode}"));
                return;
            }

            var json = await tagsResponse.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(json);
            var installed = new List<string>();
            if (document.RootElement.TryGetProperty("models", out var models) &&
                models.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in models.EnumerateArray())
                    if (item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                        installed.Add(name.GetString() ?? "");
            }

            var found = installed.Any(name =>
                string.Equals(name, model, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name.Split(':')[0], model, StringComparison.OrdinalIgnoreCase) && !model.Contains(':'));

            var now = DateTime.Now;
            if (found)
            {
                Publish(new OllamaConnectionSnapshot(OllamaConnectionState.Available,
                    endpoint, model, true, true, now,
                    $"Ollama работает. Модель {model} установлена.", null));
            }
            else
            {
                Publish(new OllamaConnectionSnapshot(OllamaConnectionState.ModelMissing,
                    endpoint, model, true, false, now,
                    installed.Count == 0
                        ? "Ollama работает, но установленных моделей не найдено."
                        : $"Ollama работает, но модель {model} не установлена.",
                    installed.Count == 0 ? "Список моделей пуст" : "Выбранная модель отсутствует"));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            PublishFailure(OllamaConnectionState.Unavailable, "Превышено время ожидания ответа Ollama.", null, endpoint, model);
        }
        catch (HttpRequestException ex)
        {
            PublishFailure(OllamaConnectionState.Unavailable, "Ollama недоступна. ASTER повторит подключение автоматически.", ex.Message, endpoint, model);
        }
        catch (Exception ex)
        {
            PublishFailure(OllamaConnectionState.ApiError, "Не удалось проверить Ollama.", ex.Message, endpoint, model);
        }
        finally { _checkGate.Release(); }
    }

    private void PublishFailure(OllamaConnectionState state, string message, string? error,
        string endpoint, string model)
    {
        var current = Current;
        Publish(new OllamaConnectionSnapshot(state, endpoint, model,
            false, null, current.LastSuccessfulCheck, message, error));
    }

    private void Publish(OllamaConnectionSnapshot snapshot)
    {
        lock (_sync) _current = snapshot;
        StatusChanged?.Invoke(snapshot);
        if (snapshot.State is OllamaConnectionState.Available or OllamaConnectionState.ModelMissing or
            OllamaConnectionState.Unavailable or OllamaConnectionState.ApiError or OllamaConnectionState.ConfigurationError or
            OllamaConnectionState.NotInstalled or OllamaConnectionState.AutoStartFailed)
            WorkspaceActivityLog.Write("OLLAMA_MONITOR", snapshot.Message + (snapshot.LastError is null ? "" : " " + snapshot.LastError));
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? lifetime;
        Task? loop;
        lock (_sync)
        {
            lifetime = _lifetime;
            loop = _loop;
            if (lifetime is null) return;
            lifetime.Cancel();
        }

        try
        {
            if (loop is not null) await loop;
        }
        catch (OperationCanceledException) { }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_lifetime, lifetime))
                {
                    _lifetime = null;
                    _loop = null;
                }
            }
            lifetime.Dispose();
            WorkspaceActivityLog.Write("OLLAMA_MONITOR", "Фоновый мониторинг Ollama остановлен.");
        }
    }

    public void Stop() => _ = StopAsync();

    public void Dispose() => Stop();
}
