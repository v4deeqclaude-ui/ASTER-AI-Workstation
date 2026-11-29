namespace ASTER.Workstation.App;

/// <summary>
/// Restricts workspace tool access to explicitly matching MCP server names.
/// </summary>
public static class McpServerSelection
{
    public static IReadOnlyList<McpServerEntry> FilterByName(
        IEnumerable<McpServerEntry> servers,
        string? requiredNameToken)
    {
        var available = (servers ?? Array.Empty<McpServerEntry>()).ToList();
        if (string.IsNullOrWhiteSpace(requiredNameToken)) return available;
        return available
            .Where(server => server is not null &&
                !string.IsNullOrWhiteSpace(server.Name) &&
                server.Name.Contains(requiredNameToken, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}
