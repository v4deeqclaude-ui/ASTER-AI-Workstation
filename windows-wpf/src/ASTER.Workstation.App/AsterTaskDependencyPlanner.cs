using System.Text.RegularExpressions;

namespace ASTER.Workstation.App;

public sealed record AsterTaskDependencyEdge(int StepPosition, int DependsOnPosition);

public sealed record AsterTaskDependencyPlan(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyDictionary<int, string> EffectiveStatuses,
    IReadOnlyList<int> ReadyPositions,
    IReadOnlyList<int> BlockedPositions);

/// <summary>
/// Deterministic dependency-graph validation and readiness calculation.
/// Edges point from a dependent step to the prerequisite step.
/// </summary>
public static class AsterTaskDependencyPlanner
{
    private static readonly Regex NumberedStep = new(
        @"^\\s*(?<position>\\d+)[.)]\\s+(?<text>.+?)\\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex DependencyMarker = new(
        @"(?:\\[|\\()\\s*(?:зависит от|depends on)\\s*[:=]\\s*(?<items>нет|none|—|-|\\d+(?:\\s*[,;]\\s*\\d+)*)\\s*(?:\\]|\\))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> PreservedStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "InProgress", "AwaitingApproval", "AwaitingVerification", "Completed",
        "Failed", "Skipped", "Blocked"
    };

    public static AsterTaskDependencyPlan Evaluate(
        IEnumerable<int> stepPositions,
        IEnumerable<AsterTaskDependencyEdge> dependencies,
        IReadOnlyDictionary<int, string>? currentStatuses = null)
    {
        var positions = (stepPositions ?? Array.Empty<int>()).ToArray();
        var edges = (dependencies ?? Array.Empty<AsterTaskDependencyEdge>()).ToArray();
        var errors = new List<string>();

        if (positions.Length == 0)
            errors.Add("План не содержит этапов.");
        if (positions.Any(position => position <= 0))
            errors.Add("Позиции этапов должны быть положительными числами.");
        if (positions.Distinct().Count() != positions.Length)
            errors.Add("План содержит повторяющиеся позиции этапов.");

        var known = positions.ToHashSet();
        var edgeKeys = new HashSet<(int Step, int Prerequisite)>();
        foreach (var edge in edges)
        {
            if (!known.Contains(edge.StepPosition) || !known.Contains(edge.DependsOnPosition))
                errors.Add($"Зависимость {edge.StepPosition} → {edge.DependsOnPosition} ссылается на отсутствующий этап.");
            if (edge.StepPosition == edge.DependsOnPosition)
                errors.Add($"Этап {edge.StepPosition} не может зависеть от самого себя.");
            if (!edgeKeys.Add((edge.StepPosition, edge.DependsOnPosition)))
                errors.Add($"Повторяется зависимость {edge.StepPosition} → {edge.DependsOnPosition}.");
        }

        if (errors.Count == 0 && HasCycle(positions, edges))
            errors.Add("Обнаружена циклическая зависимость между этапами.");

        if (errors.Count > 0)
            return new AsterTaskDependencyPlan(false, errors, new Dictionary<int, string>(), Array.Empty<int>(), positions);

        var statuses = currentStatuses ?? new Dictionary<int, string>();
        var effective = new Dictionary<int, string>();
        foreach (var position in positions.OrderBy(value => value))
        {
            var current = statuses.TryGetValue(position, out var value) ? value : "Pending";
            if (string.Equals(current, "Skipped", StringComparison.OrdinalIgnoreCase))
            {
                effective[position] = "Skipped";
                continue;
            }

            var prerequisites = edges
                .Where(edge => edge.StepPosition == position)
                .Select(edge => edge.DependsOnPosition)
                .ToArray();
            var prerequisitesCompleted = prerequisites.All(prerequisite =>
                statuses.TryGetValue(prerequisite, out var prerequisiteStatus) &&
                string.Equals(prerequisiteStatus, "Completed", StringComparison.OrdinalIgnoreCase));
            if (!prerequisitesCompleted)
            {
                // Even a previously completed/in-progress step is not trusted when its
                // mandatory prerequisites are still unresolved.
                effective[position] = "Blocked";
                continue;
            }

            if (PreservedStatuses.Contains(current))
            {
                effective[position] = NormalizeStatus(current);
                continue;
            }

            effective[position] = "Ready";
        }

        var readyPositions = effective
            .Where(pair => pair.Value == "Ready")
            .Select(pair => pair.Key)
            .OrderBy(value => value)
            .ToArray();
        var blockedPositions = effective
            .Where(pair => pair.Value == "Blocked")
            .Select(pair => pair.Key)
            .OrderBy(value => value)
            .ToArray();

        return new AsterTaskDependencyPlan(true, errors, effective, readyPositions, blockedPositions);
    }

    /// <summary>
    /// Reads explicit [зависит от: ...] markers from numbered plan lines.
    /// If no line declares dependencies, a conservative sequential chain preserves
    /// the legacy planner's step-by-step behavior.
    /// </summary>
    public static IReadOnlyList<AsterTaskDependencyEdge> ExtractDependencies(
        string answer,
        IReadOnlyList<string> steps)
    {
        if (steps is null || steps.Count < 2)
            return Array.Empty<AsterTaskDependencyEdge>();

        var declarations = new Dictionary<int, int[]>();
        foreach (Match match in NumberedStep.Matches(answer ?? string.Empty))
        {
            if (!int.TryParse(match.Groups["position"].Value, out var position))
                continue;
            var marker = DependencyMarker.Match(match.Groups["text"].Value);
            if (!marker.Success)
                continue;

            var items = marker.Groups["items"].Value.Trim();
            var prerequisites = items.Equals("нет", StringComparison.OrdinalIgnoreCase) ||
                items.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                items is "—" or "-"
                ? Array.Empty<int>()
                : Regex.Matches(items, @"\\d+")
                    .Select(item => int.Parse(item.Value))
                    .Distinct()
                    .ToArray();
            declarations[position] = prerequisites;
        }

        var edges = new List<AsterTaskDependencyEdge>();
        if (declarations.Count == 0)
        {
            for (var position = 2; position <= steps.Count; position++)
                edges.Add(new AsterTaskDependencyEdge(position, position - 1));
            return edges;
        }

        for (var position = 1; position <= steps.Count; position++)
        {
            if (declarations.TryGetValue(position, out var prerequisites))
            {
                edges.AddRange(prerequisites.Select(prerequisite =>
                    new AsterTaskDependencyEdge(position, prerequisite)));
            }
            else if (position > 1)
            {
                // Missing metadata is treated conservatively rather than as independence.
                edges.Add(new AsterTaskDependencyEdge(position, position - 1));
            }
        }

        return edges;
    }

    private static bool HasCycle(IReadOnlyCollection<int> positions, IReadOnlyCollection<AsterTaskDependencyEdge> edges)
    {
        var indegree = positions.ToDictionary(position => position, _ => 0);
        var dependents = positions.ToDictionary(position => position, _ => new List<int>());
        foreach (var edge in edges)
        {
            indegree[edge.StepPosition]++;
            dependents[edge.DependsOnPosition].Add(edge.StepPosition);
        }

        var queue = new Queue<int>(indegree.Where(pair => pair.Value == 0).Select(pair => pair.Key));
        var visited = 0;
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            visited++;
            foreach (var dependent in dependents[current])
            {
                indegree[dependent]--;
                if (indegree[dependent] == 0)
                    queue.Enqueue(dependent);
            }
        }
        return visited != positions.Count;
    }

    private static string NormalizeStatus(string status) =>
        status.Equals("ready", StringComparison.OrdinalIgnoreCase) ? "Ready" :
        status.Equals("pending", StringComparison.OrdinalIgnoreCase) ? "Pending" :
        status.Equals("inprogress", StringComparison.OrdinalIgnoreCase) ? "InProgress" :
        status.Equals("awaitingapproval", StringComparison.OrdinalIgnoreCase) ? "AwaitingApproval" :
        status.Equals("awaitingverification", StringComparison.OrdinalIgnoreCase) ? "AwaitingVerification" :
        status.Equals("completed", StringComparison.OrdinalIgnoreCase) ? "Completed" :
        status.Equals("failed", StringComparison.OrdinalIgnoreCase) ? "Failed" :
        status.Equals("skipped", StringComparison.OrdinalIgnoreCase) ? "Skipped" : "Blocked";
}
