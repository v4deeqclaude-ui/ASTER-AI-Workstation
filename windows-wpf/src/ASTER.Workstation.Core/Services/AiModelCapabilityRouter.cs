using ASTER.Workstation.Core.Models;

namespace ASTER.Workstation.Core.Services;

/// <summary>
/// Provider-neutral capability selector. It never starts or unloads a model.
/// When memory is below the caller's safety floor, it only considers models
/// whose loaded state is positively known to be true.
/// </summary>
public static class AiModelCapabilityRouter
{
    public static AiModelSelectionDecision? Select(
        IEnumerable<AiModelDescriptor> catalog,
        AiModelCapability requiredCapabilities,
        long availableMemoryBytes,
        long minimumAvailableMemoryBytes = 0,
        string? preferredProviderId = null,
        string? preferredModelId = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (requiredCapabilities == AiModelCapability.None)
            throw new ArgumentOutOfRangeException(
                nameof(requiredCapabilities),
                "Нужно указать хотя бы одну требуемую возможность модели.");
        if (availableMemoryBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(availableMemoryBytes));
        if (minimumAvailableMemoryBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(minimumAvailableMemoryBytes));

        var memoryConstrained = availableMemoryBytes < minimumAvailableMemoryBytes;
        var candidates = catalog
            .Where(model => model is not null && model.IsInstalled)
            .Where(model => (model.Capabilities & requiredCapabilities) == requiredCapabilities)
            .Where(model => !memoryConstrained || model.IsLoaded == true)
            .ToArray();

        if (candidates.Length == 0)
            return null;

        var selected = candidates
            .OrderByDescending(model =>
                !string.IsNullOrWhiteSpace(preferredModelId) &&
                string.Equals(model.ModelId, preferredModelId, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(model =>
                !string.IsNullOrWhiteSpace(preferredProviderId) &&
                string.Equals(model.ProviderId, preferredProviderId, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(model => model.IsLoaded == true)
            .ThenBy(model => model.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(model => model.ModelId, StringComparer.OrdinalIgnoreCase)
            .First();

        var reason = memoryConstrained
            ? "Выбрана установленная и уже загруженная модель с нужными возможностями: свободная память ниже безопасного порога, новые загрузки исключены."
            : "Выбрана установленная модель, поддерживающая все запрошенные возможности.";

        if (!string.IsNullOrWhiteSpace(preferredModelId) &&
            string.Equals(selected.ModelId, preferredModelId, StringComparison.OrdinalIgnoreCase))
            reason += " Совпало предпочтение модели.";
        if (!string.IsNullOrWhiteSpace(preferredProviderId) &&
            string.Equals(selected.ProviderId, preferredProviderId, StringComparison.OrdinalIgnoreCase))
            reason += " Совпало предпочтение провайдера.";

        return new AiModelSelectionDecision(selected, reason);
    }
}
