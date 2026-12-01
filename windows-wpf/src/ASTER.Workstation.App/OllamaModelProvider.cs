using System.Net.Http;
using System.Text.Json;
using ASTER.Workstation.Core.Interfaces;
using ASTER.Workstation.Core.Models;

namespace ASTER.Workstation.App;

/// <summary>
/// Ollama adapter for the provider-neutral AI model contract.
/// Discovery is read-only. Automatic model unloading remains opt-in.
/// </summary>
public sealed class OllamaModelProvider : IAiModelProvider
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly string _endpoint;
    private readonly HttpClient _http;
    private readonly AsterModelLifecycleService _lifecycle;
    private readonly bool _allowAutomaticUnload;

    public string ProviderId => "ollama";

    public OllamaModelProvider(
        string endpoint,
        HttpClient? httpClient = null,
        AsterModelLifecycleService? lifecycleService = null,
        bool allowAutomaticUnload = false)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Неверный адрес Ollama.", nameof(endpoint));

        _endpoint = uri.AbsoluteUri.TrimEnd('/');
        _http = httpClient ?? SharedHttp;
        _lifecycle = lifecycleService ?? AsterModelLifecycleService.Shared;
        _allowAutomaticUnload = allowAutomaticUnload;
    }

    public async Task<AiModelProviderHealth> CheckHealthAsync(
        CancellationToken cancellationToken = default)
    {
        var checkedAt = DateTimeOffset.UtcNow;
        try
        {
            using var response = await _http.GetAsync(
                new Uri(new Uri(_endpoint + "/"), "api/version"),
                cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new AiModelProviderHealth(
                    ProviderId, false, null, checkedAt,
                    $"Ollama вернула HTTP {(int)response.StatusCode}.");
            }

            using var document = JsonDocument.Parse(body);
            var version = document.RootElement.TryGetProperty("version", out var value) &&
                value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

            return new AiModelProviderHealth(
                ProviderId, true, version, checkedAt,
                version is null ? "Ollama API доступен; версия не указана." : "Ollama API доступен.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new AiModelProviderHealth(
                ProviderId, false, null, checkedAt, ex.Message);
        }
    }

    public async Task<IReadOnlyList<AiModelDescriptor>> GetModelsAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _lifecycle.GetSnapshotAsync(_endpoint, cancellationToken);
        if (!snapshot.IsReachable)
            throw new InvalidOperationException(
                snapshot.Warning ?? "Не удалось получить каталог моделей Ollama.");

        return snapshot.Models
            .Where(model => model.IsInstalled)
            .Select(model => DescribeModel(
                model.Name,
                isInstalled: true,
                isLoaded: snapshot.RunningStateKnown ? model.IsLoaded : null,
                loadedMemoryBytes: snapshot.RunningStateKnown && model.IsLoaded == true
                    ? model.LoadedSizeBytes
                    : null))
            .OrderBy(model => model.ModelId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<AiModelChatResponse> SendChatAsync(
        AiModelChatRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ModelId))
            throw new ArgumentException("Не указана модель.", nameof(request));
        if (request.Messages is null || request.Messages.Count == 0)
            throw new ArgumentException("Запрос должен содержать хотя бы одно сообщение.", nameof(request));
        if (request.Messages.Any(message => message is null || string.IsNullOrWhiteSpace(message.Content)))
            throw new ArgumentException("Сообщения не должны быть пустыми.", nameof(request));

        var history = request.Messages
            .Select(message => (
                Role: NormalizeRole(message.Role),
                Content: message.Content))
            .ToArray();

        var answer = await OllamaChatClient.SendAsync(
            _endpoint,
            request.ModelId,
            history,
            cancellationToken,
            think: request.EnableReasoning,
            keepAlive: request.KeepAlive ?? "10m",
            outputTokenBudget: request.MaxOutputTokens,
            allowAutomaticModelUnload: _allowAutomaticUnload,
            httpClient: _http,
            lifecycleService: _lifecycle);

        return new AiModelChatResponse(
            ProviderId, request.ModelId, answer, DateTimeOffset.UtcNow);
    }

    private static string NormalizeRole(string? role) =>
        role?.Trim().ToLowerInvariant() switch
        {
            "system" => "system",
            "assistant" => "assistant",
            _ => "user"
        };

    public static AiModelDescriptor DescribeModel(
        string modelName,
        bool isInstalled = true,
        bool? isLoaded = null,
        long? loadedMemoryBytes = null)
    {
        if (string.IsNullOrWhiteSpace(modelName))
            throw new ArgumentException("Не указано имя модели.", nameof(modelName));

        return new AiModelDescriptor(
            "ollama",
            modelName.Trim(),
            modelName.Trim(),
            GetCapabilities(modelName),
            isInstalled,
            isLoaded,
            loadedMemoryBytes);
    }

    private static AiModelCapability GetCapabilities(string modelName)
    {
        var name = modelName.ToLowerInvariant();
        if (name.Contains("embed", StringComparison.Ordinal))
            return AiModelCapability.Embeddings;

        var capabilities = AiModelCapability.Chat | AiModelCapability.TextGeneration;
        if (name.StartsWith("qwen3", StringComparison.Ordinal) ||
            name.StartsWith("phi4", StringComparison.Ordinal) ||
            name.StartsWith("gemma3", StringComparison.Ordinal))
            capabilities |= AiModelCapability.Reasoning;
        if (name.Contains("coder", StringComparison.Ordinal))
            capabilities |= AiModelCapability.CodeGeneration;
        if (name.StartsWith("gemma3", StringComparison.Ordinal))
            capabilities |= AiModelCapability.Vision;
        return capabilities;
    }
}
