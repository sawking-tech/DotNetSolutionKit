namespace DotsKit.Planning;

/// <summary>
/// An upgrade a part at a time, as dotskit upgrade goes unless --all-at-once: the shared parts first - the root and deploy, then
/// src/common and its projects, then src/capabilities - then a service folder at a time, so a team resolves the
/// conflicts of one part before the next. A part is a set of paths; every step is the same merge, of the template's
/// next output for the parts merged so far and this one over its output for the parts merged before.
/// The parts and their order derive from the structure of the tree (ADR-010): a project is a folder with a .csproj
/// (<see cref="PartMap"/>), the reference graph orders the parts, and where the graph leaves two unordered the order
/// is by name - stable, so two runs on the same inputs give the same plan.
/// </summary>
internal static class UpgradeParts
{
    /// <summary>Everything outside src/capabilities, src/common and the service folders: the root, deploy, the scripts.</summary>
    public const string Shared = "shared";

    public const string Capabilities = "capabilities";

    public const string Common = "common";

    /// <summary>The prefix of a part that is a project of src/common: each project goes on its own, as a service does.</summary>
    private const string CommonProject = Common + "/";

    /// <summary>A part every service uses, which goes before the services: shared, the capabilities, Common and its projects.</summary>
    public static bool IsShared(string part) => part is Shared or Capabilities or Common || part.StartsWith(CommonProject, StringComparison.Ordinal);

    /// <summary>
    /// The nodes of an upgrade in the order they go (ADR-010): shared first - the first node among equals, since a
    /// project cannot restore while the central files are behind - then Common's own files, then Common's projects and
    /// the capabilities in the order of what they reference, a project before those that reference it, so a type the
    /// template moves down to a project others reference arrives there before it leaves the old one. Then the service
    /// folders, each node holding its projects as children: they merge without a build between them, and the node
    /// closes as one.
    /// </summary>
    /// <param name="paths">The files of the tree, relative to its root.</param>
    /// <param name="knownWide">Whether the registry answers for a path; a path that is no module and no entry stops the run. Null is lenient: such a path goes with the shared part.</param>
    /// <param name="references">The parts each shared part references; none given, the parts the graph leaves unordered go by name.</param>
    /// <param name="gateOn">
    /// Whether the registry gives a path a gate (ADR-010): a node holding one ends with a check that must pass before the
    /// next node starts, and a node without one is merged and committed alone. Null reads no gate: every node is checked.
    /// </param>
    public static IReadOnlyList<PlanNode> Nodes(IEnumerable<string> paths, Func<string, bool>? knownWide = null,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? references = null, Func<string, bool>? gateOn = null)
    {
        var files = paths.ToList();
        var map = PartMap.Of(files);
        var byPart = files.GroupBy(p => knownWide is null ? map.PartOf(p) : map.PartOf(p, knownWide), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var middle = DependenciesFirst(byPart.Keys.Where(IsShared).Where(p => p is not (Shared or Common)).Order(StringComparer.Ordinal).ToList(),
            references ?? new Dictionary<string, IReadOnlySet<string>>());
        // Only the parts the tree has: most solutions have no src/capabilities, and a part that merges nothing would
        // still ask for a yes, build the solution and need a commit of the manifest alone.
        return new[] { Shared }.Concat(byPart.ContainsKey(Common) ? new[] { Common } : [])
            .Concat(middle)
            .Concat(byPart.Keys.Where(p => !IsShared(p)).Order(StringComparer.Ordinal))
            .Select(part => Node(part, byPart.GetValueOrDefault(part) ?? [], map, gateOn))
            .ToList();
    }

    /// <summary>The parts of a tree in the order they go: the names of <see cref="Nodes"/>.</summary>
    public static IReadOnlyList<string> In(IEnumerable<string> paths, Func<string, bool>? knownWide = null,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? references = null) =>
        [.. Nodes(paths, knownWide, references).Select(n => n.Name)];

    /// <summary>
    /// The node of a part: its paths, and each project of the part as a child - a service's projects, the
    /// capabilities' - with the files of the part that no project holds staying the node's own. A part that is one
    /// project, as common/&lt;project&gt;, is the project itself and has no child.
    /// </summary>
    private static PlanNode Node(string part, IReadOnlyList<string> paths, PartMap map, Func<string, bool>? gateOn)
    {
        var groups = paths.Where(p => map.ProjectFolderOf(p) is not null)
            .GroupBy(p => map.ProjectFolderOf(p)!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var children = groups
            .Where(g => groups.Count > 1 || ProjectPart(g.Key) != part)
            .Select(g => new PlanNode(g.Key[(g.Key.LastIndexOf('/') + 1)..], [.. g.Order(StringComparer.Ordinal)], []))
            .ToList();
        var own = (children.Count > 0 ? paths.Where(p => map.ProjectFolderOf(p) is null) : paths).Order(StringComparer.Ordinal).ToList();
        // A node ends with a check when the registry gives a gate to one of its files, or to a file of a child: a service's
        // node is checked when the projects below it carry a registry file with a gate.
        // No registry reads no gate: every node is checked, so an upgrade never walks on unbuilt code by accident.
        var gate = gateOn is null || paths.Any(gateOn);
        return new PlanNode(part, [.. own], children) { Gate = gate };
    }

    /// <summary>The part a project folder maps to on its own: common/&lt;project&gt;, the capabilities, or the project's name.</summary>
    private static string ProjectPart(string folder) => folder.Split('/') switch
    {
        ["src", Capabilities, ..] => Capabilities,
        ["src", Common, var name, ..] => CommonProject + name,
        _ => folder[(folder.LastIndexOf('/') + 1)..],
    };

    /// <summary>
    /// The parts in an order where each comes after those it references, by name among the ready; a cycle of parts
    /// that reference each other stops the plan, named, since no order of them settles their types.
    /// </summary>
    private static IEnumerable<string> DependenciesFirst(IReadOnlyList<string> parts, IReadOnlyDictionary<string, IReadOnlySet<string>> references)
    {
        var left = new List<string>(parts);
        while (left.Count > 0)
        {
            // A part whose dependencies are all placed; a part that references nothing still left is placed as it is.
            var ready = left.FirstOrDefault(p => !references.TryGetValue(p, out var uses) || !uses.Any(u => u != p && left.Contains(u)))
                ?? throw new InvalidOperationException($"The parts reference each other in a cycle, so no order of them settles their types: {string.Join(", ", left)}. "
                    + "A type the template moves from one of them to another has a destination that needs the source, and the other way too: "
                    + "name a part with --part, or take the upgrade --all-at-once, where the whole frame merges at once.");
            left.Remove(ready);
            yield return ready;
        }
    }

    /// <summary>
    /// The part this run takes: the one <paramref name="requested"/> names - shared, or a service folder by its full
    /// name or its last segment - else the first not merged. The shared parts go first, in their order: a service's files use them.
    /// </summary>
    public static string Next(IReadOnlyList<string> parts, IReadOnlyCollection<string> done, string? requested)
    {
        var left = parts.Where(p => !done.Contains(p)).ToList();
        if (left.Count == 0)
        {
            throw new InvalidOperationException($"Every part of this upgrade is merged: dotskit upgrade, without --part {requested}, finishes it.");
        }

        if (requested is null)
        {
            return left[0];
        }

        var named = Named(parts, requested);
        return (done.Contains(named), IsShared(left[0]) && named != left[0]) switch
        {
            (true, _) => throw new InvalidOperationException($"The part {named} is merged already; the parts left: {string.Join(", ", left)}."),
            (_, true) => throw new InvalidOperationException($"The shared parts go first, in order, as the services use them: dotskit upgrade --part {left[0]}."),
            _ => named,
        };
    }

    /// <summary>
    /// The part --part names: by its full name, else by the last segment of a name, which only one part may end with.
    /// </summary>
    private static string Named(IReadOnlyList<string> parts, string requested)
    {
        if (parts.FirstOrDefault(p => string.Equals(p, requested, StringComparison.OrdinalIgnoreCase)) is { } exact)
        {
            return exact;
        }

        return parts.Where(p => p.EndsWith("." + requested, StringComparison.OrdinalIgnoreCase)).ToList() switch
        {
            [var one] => one,
            [] => throw new ArgumentException($"--part {requested} is no part of this upgrade: name one of {string.Join(", ", parts)}."),
            var several => throw new ArgumentException($"--part {requested} names {string.Join(", ", several)}: name one of them in full."),
        };
    }
}

/// <summary>A step of an upgrade a part at a time: the parts merged before it and the one it merges.</summary>
/// <param name="Done">The parts merged before this step.</param>
/// <param name="Part">The part this step merges.</param>
/// <param name="Parts">
/// The parts of the upgrade, kept in the manifest from its first run; null at the first run, when the planner takes
/// them from the solution and the template's next output. A path of no part of them goes with the shared part.
/// </param>
/// <param name="MovedTo">
/// The files the template moves, each old path to its new one. A move is one change of two paths: the old path goes
/// with the part of the new one, so the step that brings the file sees it leave and arrive, and the team's changes
/// follow it, even when the move crosses parts.
/// </param>
/// <param name="Map">
/// The structure the step reads a path's part from, derived from the trees of the run; the planner sets it before the
/// step's first use.
/// </param>
/// <param name="PausedNode">The node a run before this one was paused on, from the manifest's flags: the state the plan starts in.</param>
/// <param name="InConflictNode">The node a run before this one left in conflict, from the same flags.</param>
internal sealed record PartStep(IReadOnlySet<string> Done, string Part, IReadOnlyList<string>? Parts = null,
    IReadOnlyDictionary<string, string>? MovedTo = null, PartMap? Map = null, string? PausedNode = null, string? InConflictNode = null)
{
    public bool InDone(string path) => Done.Contains(PartOf(path));

    public bool InDoneOrThis(string path) => InDone(path) || PartOf(path) == Part;

    private string PartOf(string path)
    {
        var map = Map ?? throw new InvalidOperationException("The step has no map of the trees yet: the planner sets it before the step is read.");
        return map.PartOf(MovedTo?.GetValueOrDefault(path) ?? path) is var part && (Parts is null || Parts.Contains(part)) ? part : UpgradeParts.Shared;
    }
}
