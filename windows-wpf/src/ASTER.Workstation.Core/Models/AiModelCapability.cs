namespace ASTER.Workstation.Core.Models;

[Flags]
public enum AiModelCapability
{
    None = 0,
    TextGeneration = 1 << 0,
    Chat = 1 << 1,
    Reasoning = 1 << 2,
    CodeGeneration = 1 << 3,
    Vision = 1 << 4,
    Embeddings = 1 << 5,
    ImageGeneration = 1 << 6,
    ImageEditing = 1 << 7,
    AudioInput = 1 << 8,
    AudioOutput = 1 << 9,
    VideoInput = 1 << 10,
    VideoGeneration = 1 << 11
}
