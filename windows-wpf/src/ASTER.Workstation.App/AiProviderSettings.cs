using System.IO;
using System.Text.Json;
using ASTER.Workstation.Core.Services;

namespace ASTER.Workstation.App;

public sealed class AiProviderSettings
{
    public string OllamaEndpoint { get; set; } = "http://localhost:11434";
    public string OllamaModel { get; set; } = "qwen3:1.7b";
    public string OllamaEmbeddingModel { get; set; } = "nomic-embed-text";
    public string OllamaCodingModel { get; set; } = "qwen2.5-coder:3b";
    public bool EnableAutomaticModelRouting { get; set; } = true;
    public bool EnableAutomaticModelUnload { get; set; } = false;
    public string OllamaFastModel { get; set; } = "qwen3.5:4b";
    public string OllamaDeepModel { get; set; } = "qwen3.5:9b";

    private static string SettingsFile => Path.Combine(AppPaths.SettingsDirectory, "ai-provider.json");

    public static AiProviderSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return new AiProviderSettings();
            var settings = JsonSerializer.Deserialize<AiProviderSettings>(File.ReadAllText(SettingsFile));
            return settings ?? new AiProviderSettings();
        }
        catch
        {
            return new AiProviderSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.SettingsDirectory);
        File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}