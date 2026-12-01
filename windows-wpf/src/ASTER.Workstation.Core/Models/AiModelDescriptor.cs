namespace ASTER.Workstation.Core.Models;

public sealed record AiModelDescriptor(
    string ProviderId,
    string ModelId,
    string DisplayName,
    AiModelCapability Capabilities,
    bool IsInstalled = true,
    bool? IsLoaded = null,
    long? LoadedMemoryBytes = null,
    int? ContextWindowTokens = null);
