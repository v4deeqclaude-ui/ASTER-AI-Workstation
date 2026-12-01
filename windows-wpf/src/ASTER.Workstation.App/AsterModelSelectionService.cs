using ASTER.Workstation.Core.Models;
using ASTER.Workstation.Core.Services;

namespace ASTER.Workstation.App;

public sealed record AsterModelSelectionDecision(
    string Model,
    string Profile,
    string Reason);

/// <summary>
/// Selects only models already installed in Ollama. It never downloads, removes,
/// unloads, or starts models. Memory thresholds are conservative guardrails,
/// not guarantees of runtime performance.
/// </summary>
public static class AsterModelSelectionService
{
    public static readonly long FastModelMinimumAvailableMemoryBytes =
        (long)(6.5 * 1024 * 1024 * 1024);

    public static readonly long DeepModelMinimumAvailableMemoryBytes =
        11L * 1024 * 1024 * 1024;

    private static readonly TimeSpan CatalogCacheDuration = TimeSpan.FromSeconds(30);
    private static readonly object CatalogSync = new();
    private static readonly SemaphoreSlim CatalogGate = new(1, 1);
    private static string _cachedEndpoint = "";
    private static IReadOnlyList<string> _cachedModels = Array.Empty<string>();
    private static DateTime _catalogExpiresUtc = DateTime.MinValue;

    public static async Task<IReadOnlyList<string>> GetInstalledModelsAsync(
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        var normalizedEndpoint = (endpoint ?? "").Trim().TrimEnd('/');
        lock (CatalogSync)
        {
            if (string.Equals(_cachedEndpoint, normalizedEndpoint, StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow < _catalogExpiresUtc)
                return _cachedModels.ToArray();
        }

        await CatalogGate.WaitAsync(cancellationToken);
        try
        {
            lock (CatalogSync)
            {
                if (string.Equals(_cachedEndpoint, normalizedEndpoint, StringComparison.OrdinalIgnoreCase) &&
                    DateTime.UtcNow < _catalogExpiresUtc)
                    return _cachedModels.ToArray();
            }

            var models = await OllamaChatClient.GetInstalledModelsAsync(normalizedEndpoint, cancellationToken);
            var snapshot = models
                .Where(model => !string.IsNullOrWhiteSpace(model))
                .Select(model => model.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            lock (CatalogSync)
            {
                _cachedEndpoint = normalizedEndpoint;
                _cachedModels = snapshot;
                _catalogExpiresUtc = DateTime.UtcNow.Add(CatalogCacheDuration);
            }

            return snapshot;
        }
        finally
        {
            CatalogGate.Release();
        }
    }

    public static AsterModelSelectionDecision Select(
        string configuredModel,
        string? fastModel,
        string? deepModel,
        bool requiresDeepReasoning,
        IEnumerable<string>? installedModels,
        long availableMemoryBytes,
        bool automaticRoutingEnabled = true,
        bool requiresCoding = false,
        string? codingModel = null)
    {
        var configured = (configuredModel ?? "").Trim();
        if (configured.Length == 0)
            throw new ArgumentException("Не задана резервная модель Ollama.", nameof(configuredModel));

        if (!automaticRoutingEnabled)
            return new AsterModelSelectionDecision(
                configured, "Configured", "Автоматическая маршрутизация отключена.");

        var installed = (installedModels ?? Array.Empty<string>())
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model.Trim())
            .ToArray();

        if (requiresCoding)
        {
            var capabilityCatalog = installed
                .Select(name => OllamaModelProvider.DescribeModel(name))
                .ToArray();
            var codingDecision = AiModelCapabilityRouter.Select(
                capabilityCatalog,
                AiModelCapability.CodeGeneration,
                availableMemoryBytes,
                FastModelMinimumAvailableMemoryBytes,
                preferredProviderId: "ollama",
                preferredModelId: codingModel);

            if (codingDecision is not null)
            {
                return new AsterModelSelectionDecision(
                    codingDecision.Model.ModelId,
                    "Coding",
                    codingDecision.Reason);
            }
        }

        if (!configured.StartsWith("qwen", StringComparison.OrdinalIgnoreCase))
            return new AsterModelSelectionDecision(
                configured, "Configured", "Для этой задачи нет доступной специализированной роли; сохранена настроенная модель.");

        if (requiresDeepReasoning &&
            IsInstalled(installed, deepModel) &&
            availableMemoryBytes >= DeepModelMinimumAvailableMemoryBytes)
        {
            return new AsterModelSelectionDecision(
                deepModel!.Trim(),
                "Deep",
                "Сложная задача: мощная модель установлена, а свободной RAM достаточно по консервативному порогу 11 ГиБ.");
        }

        if (IsInstalled(installed, fastModel) &&
            availableMemoryBytes >= FastModelMinimumAvailableMemoryBytes)
        {
            var reason = requiresDeepReasoning
                ? "Мощная модель отсутствует или для неё недостаточно свободной RAM; выбрана установленная быстрая модель."
                : "Для обычного запроса выбрана установленная быстрая модель; запас RAM достаточен.";

            return new AsterModelSelectionDecision(fastModel!.Trim(), "Fast", reason);
        }

        return new AsterModelSelectionDecision(
            configured,
            "ConfiguredFallback",
            "Подходящая дополнительная модель не установлена или свободной RAM недостаточно; сохранена исходная модель ASTER.");
    }

    private static bool IsInstalled(IEnumerable<string> installedModels, string? candidate) =>
        !string.IsNullOrWhiteSpace(candidate) &&
        installedModels.Any(model =>
            string.Equals(model, candidate.Trim(), StringComparison.OrdinalIgnoreCase));
}
