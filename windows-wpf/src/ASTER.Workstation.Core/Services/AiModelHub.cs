using ASTER.Workstation.Core.Interfaces;
using ASTER.Workstation.Core.Models;

namespace ASTER.Workstation.Core.Services;

/// <summary>
/// Central provider-neutral entry point for model discovery, health, capability
/// selection and chat execution. Provider-specific behavior stays behind
/// IAiModelProvider.
/// </summary>
public sealed class AiModelHub
{
    private readonly AiModelProviderRegistry _providers;

    public AiModelHub(IEnumerable<IAiModelProvider> providers)
    {
        _providers = new AiModelProviderRegistry(providers);
    }

    public IReadOnlyList<IAiModelProvider> Providers => _providers.GetProviders();

    public async Task<IReadOnlyList<AiModelDescriptor>> DiscoverModelsAsync(
        CancellationToken cancellationToken = default)
    {
        var providers = _providers.GetProviders();
        if (providers.Count == 0)
            return Array.Empty<AiModelDescriptor>();

        var catalogs = await Task.WhenAll(
            providers.Select(provider => provider.GetModelsAsync(cancellationToken)));

        return catalogs
            .SelectMany(catalog => catalog)
            .OrderBy(model => model.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(model => model.ModelId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<IReadOnlyList<AiModelProviderHealth>> CheckProvidersAsync(
        CancellationToken cancellationToken = default)
    {
        var providers = _providers.GetProviders();
        if (providers.Count == 0)
            return Array.Empty<AiModelProviderHealth>();

        return await Task.WhenAll(
            providers.Select(provider => provider.CheckHealthAsync(cancellationToken)));
    }

    public AiModelSelectionDecision? SelectModel(
        IEnumerable<AiModelDescriptor> catalog,
        AiModelCapability requiredCapabilities,
        long availableMemoryBytes,
        long minimumAvailableMemoryBytes = 0,
        string? preferredProviderId = null,
        string? preferredModelId = null) =>
        AiModelCapabilityRouter.Select(
            catalog,
            requiredCapabilities,
            availableMemoryBytes,
            minimumAvailableMemoryBytes,
            preferredProviderId,
            preferredModelId);

    public Task<AiModelChatResponse> SendChatAsync(
        string providerId,
        AiModelChatRequest request,
        CancellationToken cancellationToken = default) =>
        _providers.GetRequiredProvider(providerId).SendChatAsync(request, cancellationToken);
}
