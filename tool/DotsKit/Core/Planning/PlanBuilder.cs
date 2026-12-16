using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.PackageUpdates;
using DotsKit.Solutions;

namespace DotsKit.Core.Planning;

/// <summary>
/// The plan of an upgrade, assembled by named steps (ADR-010, docs/architecture/upgrade-engine.md):
/// From(base) → To(target) → WithRegistry → Split → Covered → Build. Each step names one fact of the
/// plan, so the plan reads as what it is - a function of the two template outputs and the registry - and what a step
/// cannot settle stops the run before anything is written. The builder holds the intermediates; <see cref="Planner"/>
/// feeds it the services and the inputs.
/// </summary>
internal sealed class PlanBuilder(IStaging staging, IRenames renames, IIgnoredFiles ignored,
    IReferenceRepair repair, IIgnoreRules rules, IStyleFormat style, IGitPatterns patterns,
    string root, Manifest? current, Manifest next, MergeMode mode, PartStep? step, CancellationToken ct,
    bool readPlan = false, IPlanStore? planStore = null, IProtectedRegistryLoader? registryLoader = null,
    IRunWorkspace? workspace = null)
{
    private readonly IPlanStore planStore = planStore ?? new FileSystemPlanStore();
    private readonly IProtectedRegistryLoader registryLoader = registryLoader ?? new FileSystemProtectedRegistryLoader();
    private string? baseDir;
    private string? nextDir;
    private int formatted;
    private IgnoreDecision ignore = IgnoreDecision.None;
    private TypeMap? types;
    private IReadOnlyDictionary<string, string> fileRenames = new Dictionary<string, string>();
    private IReadOnlyDictionary<string, ProtectedFile> registry = new Dictionary<string, ProtectedFile>();
    private StoredPlan? stored;
    private PartMap? map;
    private IReadOnlyList<string>? parts;
    private bool nodeGated = true;
    private Compensation? nodeCompensation;
    private IReadOnlySet<string> waiting = new HashSet<string>();
    private PartStep? enriched = step;
    private IReadOnlyList<string>? cachedSolutionFiles;
    private IReadOnlyList<string>? cachedBaseFiles;
    private IReadOnlyList<string>? cachedNextFiles;
    private Task<string>? pendingNext;

    private IReadOnlyList<string> RootFiles() => cachedSolutionFiles ??= [.. Folders.RelativeFiles(root)];
    private IReadOnlyList<string> BaseFiles() => baseDir is null ? [] : cachedBaseFiles ??= [.. Folders.RelativeFiles(baseDir)];
    private IReadOnlyList<string> NextFiles() => cachedNextFiles ??= [.. Folders.RelativeFiles(nextDir!)];

    private IReadOnlyList<string> AllCandidates() =>
        [.. RootFiles().Concat(NextFiles()).Concat(BaseFiles()).Distinct(StringComparer.Ordinal)];

    /// <summary>The template's output the solution came from; starts staging the target in parallel so both trees build concurrently.</summary>
    public async Task<PlanBuilder> From()
    {
        if (current is null)
        {
            baseDir = null;
            return this;
        }

        // Start staging the target tree in parallel with the base tree; To() awaits pendingNext.
        // Reproducing the existing base version skips quarantine so a solution on a deprecated release can upgrade off it.
        var fromTask = staging.BuildAsync(current, withSolutionFile: false, ct, enforceQuarantine: false);
        pendingNext = staging.BuildAsync(next, withSolutionFile: false, ct);
        try
        {
            baseDir = await fromTask;
        }
        catch
        {
            _ = pendingNext.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            throw;
        }

        return this;
    }

    /// <summary>
    /// The template's output the upgrade goes to. The team's style meets the template's on the files both sides changed,
    /// and only on them: both sides of the template are laid out by the union of the two styles, so the merge reads one
    /// style against one style; a base still in the template's style against a team that reformatted every line would
    /// make every line a change of the team's. The solution's own files are the team's and are not touched.
    /// </summary>
    public async Task<PlanBuilder> To()
    {
        nextDir = pendingNext is not null
            ? await pendingNext
            : await staging.BuildAsync(next, withSolutionFile: current is null, ct);
        pendingNext = null;
        if (baseDir is not null && !mode.NoStyle)
        {
            var both = BothChanged.CSharp(root, baseDir, nextDir);
            nextDir = await style.LaidOutAsync(root, nextDir, both, ct);
            baseDir = await style.LaidOutAsync(root, baseDir, both, ct);
            formatted = style.Formatted;
            cachedNextFiles = null;
            cachedBaseFiles = null;
        }

        return this;
    }

    /// <summary>
    /// The registry of wide-blast files (ADR-010, phase 0), matched once over every path the plan can touch: the
    /// solution's, the target's and the base's - the gate of a node and the report of what a merge reaches both read
    /// this one match. The rules of .dotskitignore hold the paths a person took out of the
    /// template's reach: the target takes them from the base, so the merge finds nothing of the template there.
    /// </summary>
    public async Task<PlanBuilder> WithRegistry()
    {
        ignore = await Ignored();
        if (current is not null)
        {
            registry = await registryLoader.Load(root, nextDir).MatchAsync(root, patterns, AllCandidates(), ct);
        }

        return this;
    }

    /// <summary>
    /// The nodes of the upgrade (ADR-010, phase 1): read from the plan file of the upgrade in progress, or derived once
    /// on its first run and written - a file that appears later, a registry that changes or a tree a person edited
    /// between nodes cannot move a path or change the order. A run that began before the plan had a file reads its
    /// parts from the manifest, migrated.
    /// </summary>
    public async Task<PlanBuilder> Split()
    {
        // The types the template moves are read from the whole outputs: a part's repair follows the moves of every part.
        types = baseDir is null ? null : TypeMap.Between(TypeIndex.Read(baseDir), TypeIndex.Read(nextDir!));
        if (enriched is null || baseDir is null)
        {
            return this;
        }

        var leftAlone = await ignored.InAsync(root, ct);
        var solutionFiles = RootFiles().Where(f => !leftAlone.Contains(f)).ToList();
        var solutionSet = solutionFiles.ToHashSet(StringComparer.Ordinal);
        var nextFiles = NextFiles();
        bool WrittenByTheTool(string path) =>
            registry.TryGetValue(path, out var entry) && entry.Class == FileClass.StructuralAggregator;
        var baseFiles = BaseFiles().ToHashSet(StringComparer.Ordinal);
        var nextSet = nextFiles.ToHashSet(StringComparer.Ordinal);
        var inDiff = solutionFiles.Where(f => baseFiles.Contains(f) || nextSet.Contains(f)
            || f.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.Ordinal);
        var planFiles = solutionFiles.Concat(nextFiles)
            .Where(p => !WrittenByTheTool(p) && (!solutionSet.Contains(p) || inDiff.Contains(p)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        // The structure every path is placed by is the whole tree's: the cut is the diff's paths, the map is the tree's (plan-cut.md, L1).
        map = PartMap.Of(solutionFiles.Concat(nextFiles));
        // The template's file moves, read before the order is built: a move is an edge of the part graph, as a type
        // move is - the part a file leaves stays broken until the part it goes to has brought it (ADR-010).
        fileRenames = baseDir is null ? new Dictionary<string, string>() : await renames.FindAsync(baseDir, nextDir!, ct);
        bool GateOn(string path) => registry.TryGetValue(path, out var entry) && entry.Gate;
        // The class of a path, as the registry states it (ADR-010): the strategy of a class may cut the plan before the
        // structure does - a file that reaches every project below it goes first, whatever folder it sits in.
        FileClass ClassOf(string path) => registry.TryGetValue(path, out var entry) ? entry.Class : FileClass.Opaque;
        // A registry that named no path of this tree has said nothing about it: there is nothing to cut by, so the
        // whole upgrade rides as one node, checked at the end - the same ride --all-at-once takes, without the flag.
        // When it named something, the structure and the registry cut the tree, and a node is checked when one of its
        // files carries a gate (ADR-010); a path neither places stops the run.
        var fromFile = readPlan ? planStore.Load(root) : null;
        stored = fromFile is { } onDisk && onDisk.To == next.Template
            ? onDisk
            : StoredPlan.Migrated(
                registry.Count == 0
                    ? [new PlanNode(UpgradeParts.Shared, [.. planFiles], []) { Gate = true }]
                    : UpgradeParts.Nodes(planFiles, knownWide: path => registry.ContainsKey(path),
                        references: ReferencesOf(solutionFiles, nextFiles, map), gateOn: GateOn, classOf: ClassOf,
                        projectGraph: ProjectGraphOf(solutionFiles, nextFiles), map: map),
                next.Template, enriched.PausedNode, enriched.InConflictNode);
        parts = enriched.Parts ?? [.. stored.Nodes.Select(n => n.Name)];
        var node = stored.Nodes.FirstOrDefault(n => n.Name == enriched.Part);
        // The rule of the check is the plan's own: the node that finishes the upgrade is checked whatever its files say
        // (ADR-010), since a break found there is a break found while the upgrade is still in a person's hands. The
        // order is the one this run goes by - the parts it was given when the first run has none of its own yet - so
        // the rule holds from the very first step, and a one-part upgrade is checked.
        var gates = stored.Nodes.Select(n => n.Gate).ToList();
        var at = parts?.ToList().IndexOf(enriched.Part) ?? -1;
        nodeGated = at < 0 ? (node?.Gate ?? true) : Plan.GatedOfNodeAt(at, gates);
        // The strategy of the node's registry files (ADR-010): the strictest answer of the entries it holds decides
        // whether a red check has a compensation at all; a node of none is ordinary, and the build decides.
        nodeCompensation = node is null ? null : CompensationOf(node);
        return this;
    }

    /// <summary>
    /// The steps of the part: the moves the template makes, the two trees cut to the parts merged and this one, the
    /// repair of the trees, and the versions the policy holds. A part follows only the moves between the parts merged
    /// so far: a type that goes to a part not yet merged keeps its using.
    /// </summary>
    public async Task<PlanBuilder> Covered()
    {
        if (enriched is null || baseDir is null)
        {
            // All at once: a package the template drops keeps its version while a project of the team's references it.
            if (baseDir is not null)
            {
                PackageVersions.KeepReferenced(nextDir!, baseDir, root, ignore.Held);
            }

            return this;
        }

        var moves = types!;
        var before = baseDir;
        var movedTo = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (to, from) in fileRenames)
        {
            movedTo.TryAdd(from, to);
        }

        var pathParts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (stored is not null)
        {
            foreach (var n in stored.Nodes)
            {
                foreach (var p in n.Paths)
                {
                    pathParts[p] = n.Name;
                }

                foreach (var child in n.Children)
                {
                    foreach (var p in child.Paths)
                    {
                        pathParts[p] = n.Name;
                    }
                }
            }
        }

        enriched = enriched with { Parts = parts, MovedTo = movedTo, Map = map, PathParts = pathParts };
        types = moves.Within(enriched.InDoneOrThis);
        (baseDir, nextDir) = (
            Folders.Overlay(baseDir, nextDir!, enriched.InDone, workspace?.NewTemp("overlay")),
            Folders.Overlay(baseDir, nextDir!, enriched.InDoneOrThis, workspace?.NewTemp("overlay")));
        cachedBaseFiles = null;
        cachedNextFiles = null;
        // The repair of the trees covers the files of the parts merged so far and this one: a file of a part not
        // merged yet is repaired on the solution's side by the build's errors and by its own part later, and the two
        // sides of a merge never carry two repairs of one file. A file the rules hold takes the base's text back after
        // the repair, since the repair writes the text of a held file as it does any other.
        await repair.BeforeBuildAsync(baseDir, moves.Within(enriched.InDone), [], ct, enriched.InDone, ignore.Held);
        await repair.BeforeBuildAsync(nextDir!, types, [], ct, enriched.InDoneOrThis, ignore.Held);
        HeldFiles.Apply(nextDir!, baseDir, ignore.Held);
        PackageVersions.KeepReferenced(baseDir, before, root, ignore.Held);
        PackageVersions.KeepReferenced(nextDir!, before, root, ignore.Held);
        // The repair by the build's errors cannot be carried by the trees: the template's files of the parts not merged
        // yet wait for their part, which brings them repaired.
        waiting = NextFiles().Where(p => !enriched.InDoneOrThis(p)).ToHashSet(StringComparer.Ordinal);
        return this;
    }

    /// <summary>The plan, whole: nothing is discovered halfway through a merge that could have been known at the start.</summary>
    public async Task<Plan> Build()
    {
        var packages = PackageVersions.Hold(baseDir, nextDir!, next.Packages, TemplateVersions.IsMajorStep(current?.Template, next.Template), ignore.Held);
        // A new solution in an empty folder is unpacked, not merged. Beside files it merges by git, like an upgrade:
        // an empty tree then stands for what the template gave before.
        var byGit = current is not null || !SolutionRoot.IsEmpty(root);
        var baseTree = baseDir ?? (byGit ? workspace?.NewTemp("empty-base") ?? Folders.NewTemp("empty-base") : null);
        IReadOnlyList<Change> changes;
        if (byGit)
        {
            changes = TemplateDiff.Of(baseTree, nextDir!);
        }
        else
        {
            var leftAlone = await ignored.InAsync(root, ct);
            changes = [.. TemplateDiff.Of(null, nextDir!).Where(c => !leftAlone.Contains(c.Path))];
        }

        // The registry answers for every path the template changes, so the report names what a merge of such a file
        // reaches and --force stops at it: filtered from the one match of WithRegistry; a new solution, whose
        // WithRegistry takes no match, matches the changed paths here, as the monolith did.
        var changed = changes.Select(c => c.Path).ToHashSet(StringComparer.Ordinal);
        var protectedFiles = current is null
            ? await registryLoader.Load(root, nextDir!).MatchAsync(root, patterns, [.. changed], ct)
            : registry.Where(kv => changed.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        if (current is null)
        {
            return new Plan(root, next, changes, MembershipChange.None, packages,
                ByGit: byGit ? (new TemplateCommit(baseTree!, "a new solution"), new TemplateCommit(nextDir!, next.Template)) : null,
                PreferTemplate: mode.PreferTemplate, MarkBase: mode.MarkBase, NextTree: nextDir, Ignore: ignore, Protected: protectedFiles);
        }

        var solutionFiles = ExistingSolutionFiles(root, registry);
        var membership = SolutionProjects.MembershipOf(root, baseDir!, nextDir!, solutionFiles);
        return new Plan(root, next, [.. changes.Where(c => !solutionFiles.Contains(c.Path))], membership, packages, types,
            (new TemplateCommit(baseDir!, current.Template), new TemplateCommit(nextDir!, next.Template)), mode.PreferTemplate, mode.MarkBase,
            Parts: parts, Waiting: waiting, BaseTree: baseDir, NextTree: nextDir, Ignore: ignore,
            Formatted: formatted, From: current.Template, Protected: protectedFiles, NodeGated: nodeGated, Stored: stored,
            NodeCompensation: nodeCompensation);
    }

    /// <summary>
    /// Every existing solution file the plan writes by dotnet sln (ADR-010): one of the structural-aggregator class,
    /// merged beside the branch and listed by its projects. A brand-new .sln (such as a newly added service's own
    /// .sln not yet on disk in root) stays in changes so the merge adds it whole from the template.
    /// </summary>
    internal static IReadOnlyList<string> ExistingSolutionFiles(string root, IReadOnlyDictionary<string, ProtectedFile> registry) =>
        [.. registry
            .Where(kv => kv.Value.Class == FileClass.StructuralAggregator
                && Layout.IsSolutionName(kv.Key)
                && File.Exists(Path.Combine(root, kv.Key)))
            .Select(kv => kv.Key)
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// The compensation of a node (ADR-010): the strictest of the strategies of the registry files it holds, its
    /// children's files among them; null when it holds none - an ordinary node, where the build decides.
    /// </summary>
    private Compensation? CompensationOf(StoredNode node)
    {
        var paths = node.Paths.Concat(node.Children.SelectMany(c => c.Paths)).ToList();
        return FileStrategy.OfNode(paths.Where(registry.ContainsKey).Select(p => registry[p]));
    }

    /// <summary>The projects each project references, the solution's and the next output's united: the graph a
    /// node's children order by, the solution file's own word (ADR-010, Split.Graph).</summary>
    private Dictionary<string, IReadOnlySet<string>> ProjectGraphOf(IReadOnlyList<string> solutionFiles, IReadOnlyList<string> nextFiles)
    {
        var graph = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var (folder, uses) in PartReferences.Projects(root, solutionFiles).Concat(PartReferences.Projects(nextDir!, nextFiles)))
        {
            graph[folder] = graph.TryGetValue(folder, out var had) ? had.Union(uses).ToHashSet(StringComparer.Ordinal) : uses;
        }

        return graph;
    }

    /// <summary>The parts a shared part references, each to the parts it uses, ordered as the reference graph orders them.</summary>
    private Dictionary<string, IReadOnlySet<string>> ReferencesOf(IReadOnlyList<string> solutionFiles, IReadOnlyList<string> nextFiles, PartMap map)
    {
        var graph = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var (part, uses) in PartReferences.Read(root, solutionFiles).Concat(PartReferences.Read(nextDir!, nextFiles)))
        {
            graph[part] = graph.TryGetValue(part, out var had) ? had.Union(uses).ToHashSet(StringComparer.Ordinal) : uses;
        }

        // A project a type leaves goes after the one it goes to - a project of Common or the capabilities: the type arrives before it leaves.
        var moves = types!.Moves
            .Select(m => (From: map.OrderablePartOf(m.From.Project), To: map.OrderablePartOf(m.To.Project)))
            .Where(m => m.From is not null && m.To is not null && m.From != m.To)
            .Select(m => (m.From!, m.To!));
        // A file the template moves is the same edge: fileRenames maps newPath -> oldPath, so the part it leaves
        // (Value) keeps its old text until the part it goes to (Key) has the new files (ADR-010).
        var fileMoves = fileRenames
            .Select(m => (From: map.PartOf(m.Value), To: map.PartOf(m.Key)))
            .Where(m => m.From != m.To);
        return PartReferences.WithMoves(graph, moves.Concat(fileMoves)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// The rules of <c>.dotskitignore</c> read at the version the solution goes to, and their effect on the template's
    /// next output: the held paths take the base's text, and a held path the template adds leaves the output. The
    /// decision goes with the plan, so the report shows what a rule held and which pins the upgrade spent.
    /// </summary>
    private async Task<IgnoreDecision> Ignored()
    {
        if (current is null)
        {
            return IgnoreDecision.None;
        }

        var decision = await rules.DecideAsync(root, LineOf(next.Template), LineOf(current.Template), AllCandidates(), ct);
        HeldFiles.Apply(nextDir!, baseDir, decision.Held);
        if (decision.Held.Count > 0)
        {
            cachedNextFiles = null;
        }
        return decision;
    }

    /// <summary>The line a pin is read and renewed by: the release an upgrade goes to, or the tool's own for the sources.</summary>
    private static string LineOf(string version) => version == TemplateSource.SourcesVersion ? ToolVersion.Current : version;
}
