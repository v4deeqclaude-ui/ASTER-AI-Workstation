using Xunit;
using ASTER.Workstation.App;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class McpServerSelectionTests
{
    [Fact]
    public void FilterByName_SelectsOnlyUnityServersCaseInsensitively()
    {
        var servers = new[]
        {
            new McpServerEntry { Name = "Unity Editor MCP", Enabled = true },
            new McpServerEntry { Name = "FL Studio Bridge", Enabled = true },
            new McpServerEntry { Name = "GitHub", Enabled = true }
        };

        var selected = McpServerSelection.FilterByName(servers, "unity");

        Assert.Single(selected);
        Assert.Equal("Unity Editor MCP", selected[0].Name);
    }

    [Fact]
    public void FilterByName_WithNoFilterPreservesAllConfiguredServers()
    {
        var servers = new[]
        {
            new McpServerEntry { Name = "Unity Editor MCP" },
            new McpServerEntry { Name = "FL Studio Bridge" }
        };

        var selected = McpServerSelection.FilterByName(servers, null);

        Assert.Equal(2, selected.Count);
    }

    [Fact]
    public void FilterByName_DoesNotMatchUnrelatedServers()
    {
        var servers = new[]
        {
            new McpServerEntry { Name = "GitHub" },
            new McpServerEntry { Name = "FL Studio Bridge" }
        };

        Assert.Empty(McpServerSelection.FilterByName(servers, "Unity"));
    }
}
