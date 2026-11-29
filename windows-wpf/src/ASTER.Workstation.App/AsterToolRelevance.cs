using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

/// <summary>
/// Lightweight bilingual relevance scoring for MCP tool discovery.
/// It is deterministic, model-free, and deliberately favors tool names over schema text.
/// </summary>
public static class AsterToolRelevance
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "это", "как", "что", "для", "или", "при", "над", "под", "про", "мне", "меня",
        "можно", "нужно", "надо", "сделай", "сделать", "пожалуйста", "покажи", "скажи",
        "помоги", "хочу", "могу", "этот", "эта", "эти", "давай", "продолжай",
        "продолжим", "дальше", "верно", "хорошо", "ок", "the", "and", "for", "with",
        "from", "this", "that", "please", "help", "can", "you"
    };

    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["останов"] = ["stop", "halt", "transport"],
        ["запуст"] = ["play", "start", "transport", "run", "launch"],
        ["воспроизвед"] = ["playback", "transport", "play"],
        ["темп"] = ["tempo", "bpm"],
        ["громк"] = ["volume", "gain", "level"],
        ["громкост"] = ["volume", "gain", "level"],
        ["плагин"] = ["plugin", "instrument", "vst"],
        ["инструмент"] = ["instrument", "plugin", "vst"],
        ["миди"] = ["midi", "note", "pattern", "sequence"],
        ["созда"] = ["create", "add", "new", "insert"],
        ["добав"] = ["add", "create", "insert"],
        ["удал"] = ["delete", "remove"],
        ["список"] = ["list", "get", "enumerate"],
        ["проект"] = ["project", "workspace", "file"],
        ["файл"] = ["file", "read", "write"],
        ["сцен"] = ["scene", "unity", "gameobject"],
        ["объект"] = ["object", "gameobject", "entity"],
        ["открой"] = ["open", "launch", "get", "list"],
        ["сохрани"] = ["save", "write", "export"],
        ["прочитай"] = ["read", "get", "fetch"],
        ["проверь"] = ["check", "inspect", "validate", "status"],
        ["найди"] = ["search", "find", "list"],
        ["измени"] = ["update", "set", "edit"],
        ["переключ"] = ["switch", "select", "set"],
        ["экспорт"] = ["export", "render", "save"],
        ["импорт"] = ["import", "load"],
        ["загрузи"] = ["upload", "load", "open"],
        ["запиши"] = ["write", "save", "record"],
        ["получи"] = ["get", "fetch", "read"],
        ["музык"] = ["music", "audio", "track", "flstudio"],
        ["юнити"] = ["unity", "scene", "gameobject"],
        ["блендер"] = ["blender", "mesh", "model", "render"]
    };

    public static int Score(string request, string toolName, string description, string inputSchema)
    {
        var requestTokens = Tokenize(request).Where(token => !StopWords.Contains(token)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (requestTokens.Count == 0) return 0;

        var expanded = new HashSet<string>(requestTokens, StringComparer.OrdinalIgnoreCase);
        foreach (var token in requestTokens)
        {
            foreach (var alias in Aliases)
            {
                if (Matches(token, alias.Key))
                {
                    foreach (var synonym in alias.Value) expanded.Add(synonym);
                }
            }
        }

        var nameTokens = Tokenize(toolName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var descriptionTokens = Tokenize(description).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var schemaTokens = Tokenize(inputSchema).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var score = WeightedMatches(requestTokens, nameTokens, 8)
            + WeightedMatches(expanded.Except(requestTokens), nameTokens, 5)
            + WeightedMatches(requestTokens, descriptionTokens, 3)
            + WeightedMatches(expanded.Except(requestTokens), descriptionTokens, 2)
            + WeightedMatches(requestTokens, schemaTokens, 1);

        if (!string.IsNullOrWhiteSpace(toolName) &&
            request.Contains(toolName, StringComparison.OrdinalIgnoreCase))
            score += 30;

        return score;
    }

    private static int WeightedMatches(IEnumerable<string> source, HashSet<string> target, int weight)
    {
        var matches = 0;
        foreach (var token in source)
            if (target.Any(candidate => Matches(token, candidate)))
                matches++;
        return matches * weight;
    }

    private static bool Matches(string left, string right)
    {
        if (left.Equals(right, StringComparison.OrdinalIgnoreCase)) return true;
        if (left.Length < 4 || right.Length < 4) return false;
        return left.StartsWith(right, StringComparison.OrdinalIgnoreCase)
            || right.StartsWith(left, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Tokenize(string value) =>
        Regex.Matches(value ?? "", @"[\p{L}\p{N}]{3,}")
            .Select(match => match.Value.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
