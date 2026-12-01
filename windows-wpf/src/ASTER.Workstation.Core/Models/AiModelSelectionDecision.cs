namespace ASTER.Workstation.Core.Models;

public sealed record AiModelSelectionDecision(
    AiModelDescriptor Model,
    string Reason);
