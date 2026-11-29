using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ASTER.Workstation.App;

public static class OpenAiResponsesClient
{
    private static readonly HttpClient DefaultHttp = new() { Timeout = TimeSpan.FromMinutes(2) };

    public static async Task<string> SendAsync(
        string apiKey,
        string model,
        IReadOnlyList<(string Role, string Content)> history,
        string? proxyAddress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Не сохранён API-ключ облачной модели. Открой настройки ASTER.");

        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Не указана облачная модель.");

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        var input = history.Select(item => new
        {
            role = item.Role is "assistant" or "system" or "developer" ? item.Role : "user",
            content = item.Content
        }).ToArray();

        request.Content = new StringContent(
            JsonSerializer.Serialize(new { model = model.Trim(), input }),
            Encoding.UTF8,
            "application/json");

        using var response = await SendRequestAsync(request, proxyAddress, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            string detail;
            try
            {
                using var error = JsonDocument.Parse(body);
                detail = error.RootElement.GetProperty("error").GetProperty("message").GetString() ?? body;
            }
            catch { detail = body; }
            throw new InvalidOperationException($"Облачный API ({(int)response.StatusCode}): {detail}");
        }

        using var document = JsonDocument.Parse(body);
        if (document.RootElement.TryGetProperty("output_text", out var outputText))
        {
            var text = outputText.GetString();
            if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
        }

        var parts = new List<string>();
        if (document.RootElement.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var part in content.EnumerateArray())
                    if (part.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
                        parts.Add(value.GetString() ?? "");
            }
        }

        var answer = string.Join(Environment.NewLine, parts).Trim();
        if (string.IsNullOrWhiteSpace(answer))
            throw new InvalidOperationException("Облачная модель вернула пустой ответ.");
        return answer;
    }

    private static async Task<HttpResponseMessage> SendRequestAsync(
        HttpRequestMessage request,
        string? proxyAddress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(proxyAddress))
            return await DefaultHttp.SendAsync(request, cancellationToken);

        if (!Uri.TryCreate(proxyAddress.Trim(), UriKind.Absolute, out var proxyUri) ||
            (proxyUri.Scheme != Uri.UriSchemeHttp && proxyUri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Неверный адрес прокси. Укажи адрес вида http://127.0.0.1:10809.");

        var handler = new HttpClientHandler
        {
            Proxy = new WebProxy(proxyUri),
            UseProxy = true
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(2) };
        try
        {
            var response = await client.SendAsync(request, cancellationToken);
            response.Content.LoadIntoBufferAsync().GetAwaiter().GetResult();
            return new OwnedHttpResponseMessage(response, client).Response;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private sealed class OwnedHttpResponseMessage : IDisposable
    {
        public HttpResponseMessage Response { get; }
        private readonly HttpClient _client;
        public OwnedHttpResponseMessage(HttpResponseMessage response, HttpClient client)
        {
            Response = response;
            _client = client;
            Response.RequestMessage!.Options.Set(new HttpRequestOptionsKey<HttpClient>("ASTER.HttpClient"), client);
        }
        public void Dispose()
        {
            Response.Dispose();
            _client.Dispose();
        }
    }
}