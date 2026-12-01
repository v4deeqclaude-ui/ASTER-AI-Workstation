using ASTER.Workstation.Core.Models;

namespace ASTER.Workstation.Core.Interfaces;

/// <summary>
/// Provider-neutral contract for discovering models, checking provider health,
/// and executing chat requests. Modality-specific contracts can extend this
/// boundary without coupling Core to a provider SDK.
/// </summary>
public interface IAiModelProvider
{
    string ProviderId { get; }

    Task<AiModelProviderHealth> CheckHealthAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AiModelDescriptor>> GetModelsAsync(
        CancellationToken cancellationToken = default);

    Task<AiModelChatResponse> SendChatAsync(
        AiModelChatRequest request,
        CancellationToken cancellationToken = default);
}
