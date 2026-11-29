namespace ASTER.Workstation.App;

public sealed record HybridAiResponse(
    string Answer,
    string Provider,
    string Model,
    bool UsedFallback);

public static class HybridAiRouter
{
    public static async Task<HybridAiResponse> SendAsync(
        AiProviderSettings settings,
        IReadOnlyList<(string Role, string Content)> history,
        string? cloudApiKey,
        CancellationToken cancellationToken = default)
    {
        var userText = history.LastOrDefault(x => x.Role == "user").Content ?? "";
        var hasCloud = !string.IsNullOrWhiteSpace(cloudApiKey);
        if (settings.RoutingMode == "Cloud" && !hasCloud)
            throw new InvalidOperationException("Выбран режим «Только облачный ИИ», но API-ключ не сохранён. Добавь его в настройках ASTER.");

        var preferCloud = settings.RoutingMode switch
        {
            "Local" => false,
            "Cloud" => true,
            _ => ShouldUseCloud(userText) && hasCloud
        };

        if (preferCloud && hasCloud)
        {
            try
            {
                var answer = await OpenAiResponsesClient.SendAsync(
                    cloudApiKey!, settings.CloudModel, history, settings.CloudProxy, cancellationToken);
                return new HybridAiResponse(answer, "Облачный ИИ", settings.CloudModel, false);
            }
            catch when (settings.FallbackToLocal && !cancellationToken.IsCancellationRequested)
            {
                var localAnswer = await OllamaChatClient.SendAsync(
                    settings.OllamaEndpoint, settings.OllamaModel, history, cancellationToken);
                return new HybridAiResponse(localAnswer, "Локальный ИИ", settings.OllamaModel, true);
            }
        }

        try
        {
            var answer = await OllamaChatClient.SendAsync(
                settings.OllamaEndpoint, settings.OllamaModel, history, cancellationToken);
            return new HybridAiResponse(answer, "Локальный ИИ", settings.OllamaModel, false);
        }
        catch when (hasCloud && settings.FallbackToCloud && !cancellationToken.IsCancellationRequested)
        {
            var answer = await OpenAiResponsesClient.SendAsync(
                cloudApiKey!, settings.CloudModel, history, settings.CloudProxy, cancellationToken);
            return new HybridAiResponse(answer, "Облачный ИИ", settings.CloudModel, true);
        }
    }

    private static bool ShouldUseCloud(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Length >= 900) return true;

        string[] indicators =
        {
            "напиши код", "создай код", "исправь ошиб", "найди ошиб", "отлад",
            "архитектур", "спроектируй", "разработай", "проанализируй проект",
            "unity", "blender", "fl studio", "сложную задачу", "подробный план",
            "сравни варианты", "исследуй", "реализуй функцию", "создай приложение",
            "разберись в проекте", "оптимизируй", "рефактор"
        };

        var normalized = text.ToLowerInvariant();
        return indicators.Any(indicator => normalized.Contains(indicator, StringComparison.Ordinal));
    }
}