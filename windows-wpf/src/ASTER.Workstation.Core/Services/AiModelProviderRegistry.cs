using ASTER.Workstation.Core.Interfaces;

namespace ASTER.Workstation.Core.Services;

/// <summary>
/// Thread-safe registry of model providers. Provider identifiers are unique
/// and compared case-insensitively.
/// </summary>
public sealed class AiModelProviderRegistry
{
    private readonly object _sync = new();
    private readonly Dictionary<string, IAiModelProvider> _providers =
        new(StringComparer.OrdinalIgnoreCase);

    public AiModelProviderRegistry(IEnumerable<IAiModelProvider>? providers = null)
    {
        if (providers is null) return;
        foreach (var provider in providers)
            Register(provider);
    }

    public void Register(IAiModelProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var providerId = provider.ProviderId?.Trim();
        if (string.IsNullOrWhiteSpace(providerId))
            throw new ArgumentException("У провайдера должен быть непустой ProviderId.", nameof(provider));

        lock (_sync)
        {
            if (_providers.ContainsKey(providerId))
                throw new InvalidOperationException($"Провайдер '{providerId}' уже зарегистрирован.");
            _providers.Add(providerId, provider);
        }
    }

    public bool TryGetProvider(string? providerId, out IAiModelProvider? provider)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            provider = null;
            return false;
        }

        lock (_sync)
            return _providers.TryGetValue(providerId.Trim(), out provider);
    }

    public IAiModelProvider GetRequiredProvider(string providerId)
    {
        if (TryGetProvider(providerId, out var provider) && provider is not null)
            return provider;
        throw new KeyNotFoundException($"AI-провайдер '{providerId}' не зарегистрирован.");
    }

    public IReadOnlyList<IAiModelProvider> GetProviders()
    {
        lock (_sync)
            return _providers.Values.ToArray();
    }
}
