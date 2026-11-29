using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterToolRelevanceTests
{
    [Fact]
    public void Score_RussianStopMusicRequest_MatchesTransportTool()
    {
        var relevant = AsterToolRelevance.Score(
            "Останови воспроизведение музыки",
            "transport_stop",
            "Stop or halt audio playback",
            "{\"type\":\"object\"}");

        var unrelated = AsterToolRelevance.Score(
            "Останови воспроизведение музыки",
            "list_project_files",
            "Enumerate files in a project folder",
            "{\"type\":\"object\"}");

        Assert.True(relevant > 0);
        Assert.True(relevant > unrelated);
    }

    [Fact]
    public void Score_RussianUnitySceneRequest_MatchesSceneTool()
    {
        var score = AsterToolRelevance.Score(
            "Проверь объекты на сцене Unity",
            "unity_get_scene_objects",
            "Inspect GameObjects in the active scene",
            "{\"properties\":{\"scene\":{\"type\":\"string\"}}}");

        Assert.True(score > 0);
    }

    [Fact]
    public void Score_IgnoresGenericStopWords()
    {
        Assert.Equal(0, AsterToolRelevance.Score(
            "Пожалуйста, помоги мне, что это такое",
            "get_project",
            "Get project details",
            "{}"));
    }

    [Fact]
    public void Score_ExactToolName_IsStronglyPreferred()
    {
        var score = AsterToolRelevance.Score(
            "Запусти инструмент flstudio_transport_play",
            "flstudio_transport_play",
            "Play music",
            "{}");

        Assert.True(score >= 30);
    }
}
