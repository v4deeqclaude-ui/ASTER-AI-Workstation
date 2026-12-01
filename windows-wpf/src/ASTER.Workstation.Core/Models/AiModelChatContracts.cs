namespace ASTER.Workstation.Core.Models;

public sealed record AiModelProviderHealth(
    string ProviderId,
    bool IsAvailable,
    string? Version,
    DateTimeOffset CheckedAtUtc,
    string? Message = null);

public sealed record AiModelChatMessage(string Role, string Content);

public sealed record AiModelChatRequest(
    string ModelId,
    IReadOnlyList<AiModelChatMessage> Messages,
    int? MaxOutputTokens = null,
    bool? EnableReasoning = null,
    string? KeepAlive = null);

public sealed record AiModelChatResponse(
    string ProviderId,
    string ModelId,
    string Content,
    DateTimeOffset CompletedAtUtc);
