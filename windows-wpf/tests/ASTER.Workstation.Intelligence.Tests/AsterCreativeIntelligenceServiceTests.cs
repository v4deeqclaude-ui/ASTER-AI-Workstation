using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterCreativeIntelligenceServiceTests
{
    [Fact]
    public void ClassifyRequest_MusicIdeaWithoutProjectTarget_RemainsAdvice()
    {
        Assert.Equal(
            AsterCreativeRequestMode.Advice,
            AsterCreativeIntelligenceService.ClassifyRequest("MUSIC", "Создай мне мелодию в стиле synthwave"));
    }

    [Fact]
    public void ClassifyRequest_UnityObjectChange_IsProjectMutation()
    {
        Assert.Equal(
            AsterCreativeRequestMode.ModifyProject,
            AsterCreativeIntelligenceService.ClassifyRequest("UNITY", "Создай объект на сцене Unity"));
    }

    [Fact]
    public void ClassifyRequest_BlenderInspection_IsReadOnlyInspection()
    {
        Assert.Equal(
            AsterCreativeRequestMode.InspectProject,
            AsterCreativeIntelligenceService.ClassifyRequest("BLENDER", "Проверь материалы в Blender"));
    }

    [Fact]
    public void ClassifyRequest_UnityExport_IsExport()
    {
        Assert.Equal(
            AsterCreativeRequestMode.ExportProject,
            AsterCreativeIntelligenceService.ClassifyRequest("UNITY", "Сделай экспорт проекта Unity"));
    }

    [Fact]
    public void BuildGuidance_SeparatesLocalInventoryFromLiveBlenderScene()
    {
        var guidance = AsterCreativeIntelligenceService.BuildGuidance("BLENDER", "Проанализируй сцену Blender");

        Assert.Contains("имена и размеры файлов", guidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Blender MCP", guidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Сначала используй безопасное чтение", guidance, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildGuidance_IsEmptyOutsideCreativeWorkspaces()
    {
        Assert.Equal("", AsterCreativeIntelligenceService.BuildGuidance("CHAT", "Создай объект"));
    }
}
