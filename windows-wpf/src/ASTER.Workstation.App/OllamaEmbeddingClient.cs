using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ASTER.Workstation.App;

/// <summary>
/// Requests vector embeddings from a local Ollama embedding model.
/// No text or vectors are sent to a cloud service.
/// </summary>
public static class OllamaEmbeddingClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static async Task<float[]> GetEmbeddingAsync(
        string endpoint,
        string model,
        string text,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Не указана локальная модель эмбеддингов Ollama.");
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Нельзя создать вектор для пустого текста.", nameof(text));

        using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        requestTimeout.CancelAfter(TimeSpan.FromSeconds(25));
        var effectiveToken = requestTimeout.Token;
        var baseUri = NormalizeEndpoint(endpoint);
        var payload = JsonSerializer.Serialize(new { model, input = text });
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "api/embed"))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };

        using var modelSlot = await AsterResourceIntelligenceService.AcquireModelSlotAsync(effectiveToken);
        using var response = await Http.SendAsync(request, effectiveToken);
        var body = await response.Content.ReadAsStringAsync(effectiveToken);
        if (!response.IsSuccessStatusCode)
        {
            string detail;
            try
            {
                using var error = JsonDocument.Parse(body);
                detail = error.RootElement.TryGetProperty("error", out var value)
                    ? value.GetString() ?? body
                    : body;
            }
            catch { detail = body; }

            throw new InvalidOperationException(
                $"Локальные эмбеддинги Ollama ({(int)response.StatusCode}): {detail}");
        }

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("embeddings", out var embeddings) ||
            embeddings.ValueKind != JsonValueKind.Array ||
            embeddings.GetArrayLength() == 0 ||
            embeddings[0].ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Ollama не вернула вектор эмбеддинга.");

        var vector = embeddings[0].EnumerateArray()
            .Select(value => value.GetSingle())
            .ToArray();
        if (vector.Length == 0 || vector.Any(value => !float.IsFinite(value)))
            throw new InvalidOperationException("Ollama вернула некорректный вектор эмбеддинга.");

        return vector;
    }

    private static Uri NormalizeEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Неверный адрес Ollama. Используй http://localhost:11434.");
        return uri;
    }
}
