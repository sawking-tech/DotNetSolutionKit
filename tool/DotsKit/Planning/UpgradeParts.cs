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

    /// <summary>
    /// Whether a part is a service's: its name is the folder of src/services it stands for, and its projects merge with
    /// it as the node's children. Every other part - the shared one, a project of common, of a capability, of a module
    /// the template added - is ordered by the reference graph.
    /// </summary>
    public static bool IsService(string part, IReadOnlySet<string> services) => services.Contains(part);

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
    /// <param name="classOf">
    /// The class of a path (ADR-010): the strategy of a class may cut the plan before the structure does, and a file
    /// whose merge reaches every project below it goes with the shared node. Null reads no class: the structure cuts.
    /// </param>
    /// <param name="projectGraph">The projects each project references, each as its own folder: a node's children
    /// order by it, the used project before its user (ADR-010, Split.Graph). Null orders by the name.</param>
    /// <param name="map">The structure the paths are placed by: the whole tree's, not the diff's. Null builds it from the paths.</param>
    public static IReadOnlyList<PlanNode> Nodes(IEnumerable<string> paths, Func<string, bool>? knownWide = null,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? references = null, Func<string, bool>? gateOn = null,
        Func<string, FileClass>? classOf = null, IReadOnlyDictionary<string, IReadOnlySet<string>>? projectGraph = null,
        PartMap? map = null)
    {
        var files = paths.ToList();
        // The structure the paths are placed by is the whole tree's, not the diff's: a project the upgrade does not
        // touch still holds its files, and those files' part is the project's. The cut itself is the diff's paths.
        var structure = map ?? PartMap.Of(files);
        // The strategy of a file cuts the plan before the structure does (ADR-010): a file whose merge reaches every
        // project below it - a build import, a central file of versions - goes with the shared node, before any project,
        // whatever folder it sits in. The rest the structure places, and a file of no cut is its folder's own.
        var byPart = files.GroupBy(p => knownWide is null ? structure.PartOf(p) : structure.PartOf(p, knownWide), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        if (classOf is not null)
        {
            var whole = files.Where(f => FileStrategy.Of(classOf(f)).Split is Split.Whole).ToHashSet(StringComparer.Ordinal);
            if (whole.Count > 0)
            {
                // Taken out of every part first, then given to the shared one: a file of a whole-file class acts on every
                // project below it, so its own folder's part cannot carry it before the others see it.
                foreach (var list in byPart.Values)
                {
                    list.RemoveAll(whole.Contains);
                }

                // Prune non-shared parts emptied by Split.Whole hoisting so no phantom empty stage is emitted.
                foreach (var empty in byPart.Where(kv => kv.Key != Shared && kv.Value.Count == 0).Select(kv => kv.Key).ToList())
                {
                    byPart.Remove(empty);
                }

                byPart.TryGetValue(Shared, out var own);
                byPart[Shared] = [.. own ?? [], .. whole.Order(StringComparer.Ordinal)];
            }
        }
        // A part is a service's when a path of it sits under src/services: that folder is the template's own fact, not
        // a name a part may not carry - a service's projects merge with its node, and the node is the folder itself.
        var services = byPart.Where(kv => kv.Value.Any(p => Layout.ServiceFolderOf(p) is not null)).Select(kv => kv.Key)
            .ToHashSet(StringComparer.Ordinal);
        // One order for every part the graph can order, whatever its folder is called: shared first - a project cannot
        // restore while the central files are behind - then the graph, a part before those that reference it, and among
        // equals by name. A service's node is no part of it: its projects merge with it and the services come after.
        var graph = references ?? new Dictionary<string, IReadOnlySet<string>>();
        var shared = ByLevels(
            byPart.Keys.Where(p => !IsService(p, services)).Where(p => p != Shared).Order(StringComparer.Ordinal).ToList(),
            graph);
        // The services order among themselves by their projects' references, as the shared parts do: a service whose
        // project another service's project uses comes before that one (part-references tests carry the edge).
        var serviceParts = ByLevels(services.Order(StringComparer.Ordinal).ToList(), graph);
        // Only the parts the tree has: a part that merges nothing would still ask for a yes, build and need a commit.
        // The shared node comes first whatever holds it: a project cannot restore while the central files are behind.
        var order = new[] { Shared }.Concat(shared.Where(p => p != Shared)).Concat(serviceParts)
            .Where(p => p == Shared || byPart.ContainsKey(p)).Distinct(StringComparer.Ordinal).ToList();
        var nodes = order
            .Select(part => Node(part, byPart.GetValueOrDefault(part) ?? [], structure, gateOn, projectGraph))
            .ToList();
        // Every path the tree changes lands in a node, its own or a child's: a cut that loses one merges it
        // nowhere, which is a defect of the derivation and not of the tree. Asserted here, not held by the
        // construction - the surgery of the whole-file class and the grouping of children both move paths, and a
        // future edit of either loses one silently without this.
        var placed = nodes.SelectMany(n => n.Paths.Concat(n.Children.SelectMany(c => c.Paths))).ToHashSet(StringComparer.Ordinal);
        var lost = files.Where(f => !placed.Contains(f)).Order(StringComparer.Ordinal).ToList();
        if (lost.Count > 0)
        {
            throw new InvalidOperationException(
                $"The plan holds {lost.Count} file(s) of the diff in no node, which is a defect of the cut: {string.Join(", ", lost.Take(8))}"
                + (lost.Count > 8 ? $" and {lost.Count - 8} more." : string.Empty));
        }

        return nodes;
    }

    /// <summary>The children of a node in the order their projects' references state - a project before the
    /// projects that use it, the solution file's own graph (<see cref="Split.Graph"/>), by name among the ready.
    /// No graph read: the name's order, as it has been.</summary>
    private static List<PlanNode> ChildrenOrdered(List<IGrouping<string, string>> groups,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? projectGraph)
    {
        var named = groups.Select(g => (Folder: g.Key, Node: new PlanNode(g.Key[(g.Key.LastIndexOf('/') + 1)..], [.. g.Order(StringComparer.Ordinal)], []))).ToList();
        if (projectGraph is null || named.Count < 2)
        {
            return named.Select(n => n.Node).ToList();
        }

        var uses = named.ToDictionary(
            n => n.Folder,
            n => projectGraph.TryGetValue(n.Folder, out var set) ? set : new HashSet<string>(StringComparer.Ordinal),
            StringComparer.Ordinal);
        var order = DependenciesFirst(named.Select(n => n.Folder).Order(StringComparer.Ordinal).ToList(), uses).ToList();
        var at = order.Select((folder, index) => (Folder: folder, Index: index)).ToDictionary(x => x.Folder, x => x.Index, StringComparer.Ordinal);
        return named.OrderBy(n => at.TryGetValue(n.Folder, out var index) ? index : int.MaxValue)
            .ThenBy(n => n.Node.Name, StringComparer.Ordinal)
            .Select(n => n.Node)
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
    private static PlanNode Node(string part, IReadOnlyList<string> paths, PartMap map, Func<string, bool>? gateOn,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? projectGraph)
    {
        var groups = paths.Where(p => map.ProjectFolderOf(p) is not null)
            .GroupBy(p => map.ProjectFolderOf(p)!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var children = ChildrenOrdered(
            [.. groups.Where(g => groups.Count > 1 || ProjectPart(g.Key, map) != part)], projectGraph);
        var own = (children.Count > 0 ? paths.Where(p => map.ProjectFolderOf(p) is null) : paths).Order(StringComparer.Ordinal).ToList();
        // A node ends with a check when the registry gives a gate to one of its files, or to a file of a child: a service's
        // node is checked when the projects below it carry a registry file with a gate.
        // No registry reads no gate: every node is checked, so an upgrade never walks on unbuilt code by accident.
        var gate = gateOn is null || paths.Any(gateOn);
        return new PlanNode(part, [.. own], children) { Gate = gate };
    }

    /// <summary>
    /// The part a project folder maps to on its own. A project is its own part wherever it sits, so the part of a
    /// folder is the folder's own view of it, which is what <see cref="PartMap"/> says: nothing here reads a name.
    /// </summary>
    private static string ProjectPart(string folder, PartMap map) => map.PartOf(folder + "/x.csproj");

    /// <summary>
    /// The parts by the levels of the graph (docs/architecture/plan-cut.md): level 0 uses nothing, level k+1 uses
    /// only the levels below. A level is an antichain - no edge joins two parts of one level - so the order inside
    /// it is the name, and every prefix of the levels compiles. The levels are the fewest stages the graph allows:
    /// each edge crosses a boundary, and one stage holds one level.
    /// </summary>
    private static List<string> ByLevels(IReadOnlyList<string> parts, IReadOnlyDictionary<string, IReadOnlySet<string>> references)
    {
        var partSet = parts.ToHashSet(StringComparer.Ordinal);
        var levels = new Dictionary<string, int>(StringComparer.Ordinal);
        var inProgress = new HashSet<string>(StringComparer.Ordinal);
        int Level(string part)
        {
            if (levels.TryGetValue(part, out var known))
            {
                return known;
            }

            if (!inProgress.Add(part))
            {
                throw CycleOf([.. inProgress.Order(StringComparer.Ordinal)]);
            }

            var below = references.TryGetValue(part, out var uses)
                ? uses.Where(u => !string.Equals(u, part, StringComparison.Ordinal) && partSet.Contains(u)).ToList()
                : [];
            var level = below.Count == 0 ? 0 : 1 + below.Max(Level);
            inProgress.Remove(part);
            return levels[part] = level;
        }

        return parts.OrderBy(Level).ThenBy(p => p, StringComparer.Ordinal).ToList();
    }

    private static InvalidOperationException CycleOf(IReadOnlyList<string> left) =>
        new($"The parts reference each other in a cycle, so no order of them settles their types: {string.Join(", ", left)}. "
            + "A type the template moves from one of them to another has a destination that needs the source, and the other way too: "
            + "name a part with --part, or take the upgrade --all-at-once, where the whole frame merges at once.");

    /// <summary>
    /// The parts in an order where each comes after those it references, by name among the ready; a cycle of parts
    /// that reference each other stops the plan, named, since no order of them settles their types.
    /// </summary>
    private static IEnumerable<string> DependenciesFirst(IReadOnlyList<string> parts, Dictionary<string, IReadOnlySet<string>> references)
    {
        var left = new List<string>(parts);
        while (left.Count > 0)
        {
            // A part whose dependencies are all placed; a part that references nothing still left is placed as it is.
            var ready = left.FirstOrDefault(p => !references.TryGetValue(p, out var uses) || !uses.Any(u => u != p && left.Contains(u)))
                ?? throw CycleOf(left);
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
        // --part is the way a person takes one part out of order, as upgrading.md tells them: a run without it goes by
        // the plan, and a part already merged is refused by name rather than merged twice.
        return done.Contains(named)
            ? throw new InvalidOperationException($"The part {named} is merged already; the parts left: {string.Join(", ", left)}.")
            : named;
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
/// <param name="PathParts">Node assignment per path from the stored plan, taking precedence over structural placement.</param>
internal sealed record PartStep(IReadOnlySet<string> Done, string Part, IReadOnlyList<string>? Parts = null,
    IReadOnlyDictionary<string, string>? MovedTo = null, PartMap? Map = null, string? PausedNode = null, string? InConflictNode = null,
    IReadOnlyDictionary<string, string>? PathParts = null)
{
    public bool InDone(string path) => Done.Contains(PartOf(path));

    public bool InDoneOrThis(string path) => InDone(path) || PartOf(path) == Part;

    private string PartOf(string path)
    {
        var resolved = MovedTo?.GetValueOrDefault(path) ?? path;
        if (PathParts is not null && PathParts.TryGetValue(resolved, out var assigned))
        {
            return assigned;
        }

        var map = Map ?? throw new InvalidOperationException("The step has no map of the trees yet: the planner sets it before the step is read.");
        var part = map.PartOf(resolved);
        return Parts is null || Parts.Contains(part, StringComparer.Ordinal) ? part : UpgradeParts.Shared;
    }
}
