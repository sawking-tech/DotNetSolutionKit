using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Solutions;

namespace DotsKit.Core.Planning;

/// <summary>
/// Writes a plan: the files - by the tool, or by a git merge of the template's output - then the manifest and the
/// projects of All.sln in one transaction, which all land or none does.
/// </summary>
internal interface IPlanWriter
{
    /// <summary>Writes the plan, repairs what the text shows of the types the template moved, and says what is left.</summary>
    /// <param name="plan">The plan to write.</param>
    /// <param name="mergeStands">
    /// The node's merge is in the tree already - a run back through <c>--continue</c> after a conflict the person
    /// resolved, or after a pause: the merge does not run again, and what the write does is the repair, the manifest
    /// and the membership. A merge run over its own resolution would conflict with the person's lines anew.
    /// </param>
    /// <param name="ct">Cancels the write.</param>
    Task<WriteResult> WriteAsync(Plan plan, bool mergeStands, CancellationToken ct);
}

/// <summary>The files left in conflict, the files --force took the template's side in, the repairs before the build that changed a file, what the review of .dotskitignore says, and any repair notes.</summary>
internal sealed record WriteResult(IReadOnlyList<string> Conflicts, IReadOnlyList<Repair> Repaired, IReadOnlyList<string> Taken, IReadOnlyList<string> Pins, IReadOnlyList<string>? Notes = null)
{
    public IReadOnlyList<string> RepairNotes => Notes ?? [];

    public WriteResult(IReadOnlyList<string> conflicts, IReadOnlyList<Repair> repaired, IReadOnlyList<string> taken)
        : this(conflicts, repaired, taken, [])
    {
    }

    public static readonly WriteResult Nothing = new([], [], [], []);
}

internal sealed class PlanWriter(ISolutionProjects projects, IGitMerge git, IReferenceRepair repair) : IPlanWriter
{
    public async Task<WriteResult> WriteAsync(Plan plan, bool mergeStands, CancellationToken ct)
    {
        var transaction = new FileTransaction(plan.Root);
        IReadOnlyList<string> conflicts;
        if (plan.ByGit is var (@base, next) && !mergeStands)
        {
            // The registry's word on --force (ADR-010): a file whose entry forbids it keeps its conflict whatever the flag.
            var protectedFromForce = (plan.Protected ?? new Dictionary<string, ProtectedFile>())
                .Where(f => !f.Value.AllowForce).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
            // The registry's word on who writes the file (ADR-010): a structural-aggregator is written by dotnet sln
            // from the projects it lists, so the merge leaves it out of the template's tree altogether.
            var writtenByTheTool = plan.Membership.Solutions.Select(s => s.SolutionFile).ToHashSet(StringComparer.Ordinal);
            // The registry's word on the atomic class (ADR-010): the file is never line-merged - the merge leaves
            // it whole by one side or standing as one conflict, whatever the flags say.
            var atomic = (plan.Protected ?? new Dictionary<string, ProtectedFile>())
                .Where(f => f.Value.Class == FileClass.Atomic).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
            conflicts = await git.MergeAsync(plan.Root, @base, next, plan.PreferTemplate, plan.MarkBase, ct, protectedFromForce, writtenByTheTool, atomic);
            AddWhatTheBranchLeftOut(plan, transaction);
        }
        else if (plan.ByGit is null)
        {
            foreach (var change in plan.Changes)
            {
                Add(transaction, change);
            }

            // The tool's own write never merges: nothing it writes can stay in conflict.
            conflicts = [];
        }
        else
        {
            // The node's merge stands in the tree: a person's resolution of its conflicts is committed, or the pause
            // held the written part. Merging again would read the resolution as the team's side and conflict with it.
            conflicts = [];
        }
        var mergedByGit = plan.ByGit is not null && !mergeStands;
        try
        {
            // The manifest names the files the merge left in conflict, so the run after the resolution says what is left of
            // them rather than starting the count over (ADR-010).
            transaction.Write(Layout.ManifestPath, System.Text.Encoding.UTF8.GetBytes(
                plan.Written(conflicts.Count > 0).WithConflicts(conflicts).Serialize()));
            // A pin the upgrade spends is written back beside the merge, with the lines the team wrote around it: the
            // team sees the change in the review, git commits it with the part, and git merge --abort puts it back too.
            // Every file of the rules takes its own share of the spent pins, wherever in the tree it sits.
            IReadOnlyList<string> pins = [];
            List<string> reviewed = [];
            foreach (var file in DotskitIgnores.Load(plan.Root))
            {
                if (PinReview.Of(file, Spent(plan), plan.Ignore?.Version ?? plan.Next.Template) is not { Lines.Count: > 0 } review)
                {
                    continue;
                }

                transaction.Write(file.PathIn(plan.Root), System.Text.Encoding.UTF8.GetBytes(review.Text));
                reviewed.Add(file.PathIn(plan.Root));
                pins = [.. pins, .. review.Lines];
            }

            foreach (var solution in plan.Membership.Solutions.Where(s => !s.Change.IsEmpty))
            {
                transaction.Guard(solution.SolutionFile);
            }

            if (plan.ByGit is null)
            {
                await transaction.CommitAsync(() => ApplyMembershipAsync(plan, ct));
                var (repaired, notes) = await RepairWrittenAsync(plan, conflicts, ct);
                return new(conflicts, repaired, [], pins, notes);
            }

            var solutionFilesToStage = SolutionFilesToStage(plan);
            var (mergedRepaired, mergedNotes) = await WriteBesideTheMergeAsync(plan, transaction, reviewed, conflicts, solutionFilesToStage, ct);
            return new(conflicts, mergedRepaired, git.Taken, pins, mergedNotes);
        }
        catch (Exception failure) when (mergedByGit)
        {
            await git.AbortKeepingTheCauseAsync(plan.Root, failure);
            throw;
        }
    }

    private static IReadOnlyList<string> SolutionFilesToStage(Plan plan)
    {
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var solution in plan.Membership.Solutions)
        {
            files.Add(solution.SolutionFile);
        }

        foreach (var change in plan.Changes.Where(c => Layout.IsMainSolutionFile(c.Path)))
        {
            files.Add(change.Path);
        }

        if (files.Count == 0 && Directory.Exists(Layout.ServicesOf(plan.Root)))
        {
            var found = Directory.GetFiles(Layout.ServicesOf(plan.Root), Layout.SolutionPattern);
            if (found.Length == 1)
            {
                files.Add(Path.GetRelativePath(plan.Root, found[0]).Replace('\\', '/'));
            }
        }

        return [.. files.Order(StringComparer.Ordinal)];
    }
    /// <summary>
    /// The usings of namespaces the template gave up, repaired from the text before any build, in every project of
    /// the solution; a part of an upgrade a part at a time repairs by the moves of the parts merged so far.
    /// </summary>
    private async Task<(IReadOnlyList<Repair> Repaired, IReadOnlyList<string> Notes)> RepairAsync(Plan plan, IReadOnlyList<string> conflicts, CancellationToken ct)
    {
        // A file the rules hold is no file to repair, whatever the shape of the repair: the upgrade writes no line of
        // it, a using of a moved type and a project's reference alike. The template's frame first: the references
        // between its projects as its next version has them.
        var held = plan.Ignore?.Held ?? new HashSet<string>();
        var left = conflicts.Concat(held).ToHashSet(StringComparer.Ordinal);
        // Central package management reads the solution's own projects and the central file, not the template's
        // trees: a version a project names goes to the central file on every run, a resumed one included.
        var central = await repair.ApplyAsync(PackageUpdates.CentralVersions.Decide(plan.Root, left), ct);
        IReadOnlyList<Repair> frame = plan.NextTree is null || plan.BaseTree is null
            ? central
            : [.. central, .. await repair.ApplyAsync(TemplateReferences.Decide(plan.Root, plan.BaseTree, plan.NextTree, left), ct)];
        if (plan.Types is null)
        {
            return (frame, []);
        }

        var notes = new List<string>();
        var before = await repair.BeforeBuildAsync(plan.Root, plan.Types, conflicts, ct, held: held, notes: notes);
        return ([.. frame, .. before], notes);
    }

    /// <summary>
    /// The repair of a write the tool made itself, which runs once its files are written: a repair that stops, by an error or a
    /// cancel, says that the files are written, as no undo follows it.
    /// </summary>
    private async Task<(IReadOnlyList<Repair> Repaired, IReadOnlyList<string> Notes)> RepairWrittenAsync(Plan plan, IReadOnlyList<string> conflicts, CancellationToken ct)
    {
        try
        {
            return await RepairAsync(plan, conflicts, ct);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            var why = e is OperationCanceledException ? "it was cancelled" : e.Message.Split('\n')[0].Trim();
            throw new InvalidOperationException($"The files are written, and the repair of usings and references stopped: {why}. git diff shows what is written.", e);
        }
    }

    /// <summary>
    /// The spent pins with whether the solution still differs from the template there, once the merge is written: a file
    /// the team edited differs and keeps its rule for another round; one the merge brought to the template's own text
    /// matches it, and its rule goes. The paths are the ones git itself read the rule to name.
    /// </summary>
    private static IReadOnlyList<(IgnoreRule Rule, bool Difference)> Spent(Plan plan) =>
        plan.Ignore is not { Spent.Count: > 0 } ignore || plan.NextTree is null
            ? []
            : [.. ignore.Spent.Select(rule => (rule, StaysDifferent(rule, plan, ignore)))];

    private static bool StaysDifferent(IgnoreRule rule, Plan plan, IgnoreDecision ignore)
    {
        foreach (var path in ignore.PathsOf.GetValueOrDefault(rule) ?? new HashSet<string>())
        {
            var template = Path.Combine(plan.NextTree!, path);
            var solution = Path.Combine(plan.Root, path);
            if (!File.Exists(solution))
            {
                continue;
            }

            if (!File.Exists(template) || !Same(File.ReadAllText(template), File.ReadAllText(solution)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Two texts equal, whether written on two OSes: the line ends of each are read as one.</summary>
    private static bool Same(string left, string right) =>
        left.ReplaceLineEndings("\n").Equals(right.ReplaceLineEndings("\n"), StringComparison.Ordinal);

    /// <summary>
    /// The manifest, All.sln and the files the repair changed join git's merge, so committing it takes them and
    /// <c>git merge --abort</c> puts them back; a failure here undoes the merge as well as the files. Staging and the
    /// repair run inside the transaction, so a failure of either takes back what it wrote - the manifest, All.sln and
    /// the files the branch left out, which git does not know - and the abort takes back the merge. The repair
    /// leaves a file in conflict alone, so staging never marks one resolved.
    /// </summary>
    private async Task<(IReadOnlyList<Repair> Repaired, IReadOnlyList<string> Notes)> WriteBesideTheMergeAsync(Plan plan, FileTransaction transaction, List<string> reviewed, IReadOnlyList<string> conflicts, IReadOnlyList<string> solutionFiles, CancellationToken ct)
    {
        IReadOnlyList<Repair> repaired = [];
        IReadOnlyList<string> notes = [];
        await transaction.CommitAsync(async () =>
        {
            await ApplyMembershipAsync(plan, ct);
            await git.StageAsync(plan.Root, [Layout.ManifestPath, .. solutionFiles], ct);
            // A file the team may have put into its own .gitignore: a merge commit takes it whole, as the team's own
            // file, so it is staged whether the solution's rules hide it or not.
            if (reviewed.Count > 0)
            {
                await git.StageAsync(plan.Root, reviewed, ct, force: true);
            }
            (repaired, notes) = await RepairAsync(plan, conflicts, ct);
            var written = repaired.Select(RepairReport.FileOf).Concat(repaired.OfType<CentralizeVersion>().Select(c => c.Central))
                .Select(f => Path.GetRelativePath(plan.Root, f).Replace('\\', '/')).Distinct().ToList();
            if (written.Count > 0)
            {
                await git.StageAsync(plan.Root, written, ct);
            }
        });
        return (repaired, notes);
    }

    /// <summary>A deletion carries no content; everything else the plan carries is written as it is.</summary>
    private static void Add(FileTransaction transaction, Change change)
    {
        if (change.Kind == ChangeKind.Delete)
        {
            transaction.Delete(change.Path);
        }
        else if (change.Content is not null)
        {
            transaction.Write(change.Path, change.Content.ToBytes());
        }
    }

    /// <summary>
    /// A file the template adds that the merge left off the branch (<see cref="IGitMerge.LeftOut"/>): one the
    /// solution's git ignores, as the secrets file of a new service. The tool writes it beside the merge; a file
    /// of that name the team has already stays as it is.
    /// </summary>
    private void AddWhatTheBranchLeftOut(Plan plan, FileTransaction transaction)
    {
        foreach (var added in plan.Changes.Where(c =>
            c.Kind == ChangeKind.Add && git.LeftOut.Contains(c.Path) && !File.Exists(Path.Combine(plan.Root, c.Path))))
        {
            Add(transaction, added);
        }
    }

    private async Task ApplyMembershipAsync(Plan plan, CancellationToken ct)
    {
        // Every solution file the plan touches, each by dotnet sln in its own folder (ADR-010): the projects it lists
        // change in parts of their own, and a merge of its GUID lines settles nothing. The plan's membership covers the
        // whole upgrade, while a stage brings the projects of its own part alone: dotnet sln takes the projects this
        // stage has just written and drops the ones its merge has just removed (ADR-010, phase 2b) - a project of a part
        // not merged yet is no part of this graph, and the stage that brings it adds it then.
        foreach (var (relative, change) in plan.Membership.Solutions.Select(s => (s.SolutionFile, s.Change)))
        {
            var folder = Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? "";
            var solutionFile = Path.Combine(plan.Root, relative);
            bool InTree(string project) => File.Exists(Path.GetFullPath(Path.Combine(plan.Root, folder, project)));
            var added = change.Add.Where(InTree).ToList();
            var removed = change.Remove.Where(p => !InTree(p)).ToList();
            if (added.Count == 0 && removed.Count == 0)
            {
                continue;
            }

            await projects.AddAsync(solutionFile, added, ct);
            await projects.RemoveAsync(solutionFile, removed, ct);
        }
    }
}
