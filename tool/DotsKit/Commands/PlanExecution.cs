using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Planning;
using DotsKit.Solutions;

namespace DotsKit.Commands;

/// <summary>
/// The end every command that changes a solution shares: show the plan, ask, write it in one transaction, then
/// build - or stop at the conflicts a person resolves first. The plan holds the files as they were read: the tree is
/// written only while it is as the command found it (<see cref="TreeStart"/>), so a file saved, a branch checked out
/// or a commit made while the plan was built or waited for a yes is not written over.
/// </summary>
internal sealed class PlanExecution(PlanReport report, IPlanWriter writer, IBuilder builder, ReferenceRepair repair, ITerminal terminal, IGit git)
{
    public async Task<ExitCode> RunAsync(Plan plan, Options options, TreeStart start, CancellationToken ct) =>
        (await ExecuteAsync(plan, options, start, ct)).Code;

    /// <summary>Executes the plan and reports whether the plan was actually written (false when the user declined confirmation).</summary>
    public async Task<(ExitCode Code, bool Written)> ExecuteAsync(Plan plan, Options options, TreeStart start, CancellationToken ct)
    {
        report.Show(plan);
        if (!options.Yes && !terminal.Confirm("Write these changes?"))
        {
            terminal.Info("Nothing written: answer y to write, or pass --yes where no one can answer.");
            return (ExitCode.Failed, false);
        }

        if (!await start.IsStillAsync(git, plan.Root, ct))
        {
            throw new InvalidOperationException("The working tree, a file of it or its commit changed after the command started: nothing is written; run the command again on the tree as it is now.");
        }

        var written = await writer.WriteAsync(plan, MergeStands(plan.Root), ct);
        // The merge is written and its usings and references are repaired: the node has been adapted to the release
        // (ADR-010). The plain path comes from Merging; a run back through --continue after a conflict was already
        // moved to Adapting by the command, and a run resumed from a pause was left in Checking - both hold a node
        // whose merge stands in the tree, so the merge did not run again and the state stays where it is.
        if (StoredPlan.Load(plan.Root) is { State: RunState.Merging } journal)
        {
            journal.At(RunState.Adapting, mayEnterFromOutside: true).Write(plan.Root);
        }
        ShowRepairs("before the build, for the namespaces the template gave up", written.Repaired);
        if (written.Pins.Count > 0)
        {
            terminal.Info($"{DotskitIgnores.FileName}: {written.Pins.Count} pin(s) the upgrade spent, the file brings them to the review:");
            foreach (var line in written.Pins)
            {
                terminal.Info($"  {line}");
            }
        }
        if (written.Taken.Count > 0)
        {
            terminal.Info($"By --force, the template's side took over in {written.Taken.Count} file(s):");
            foreach (var path in written.Taken)
            {
                terminal.Info($"  {path}");
            }
        }
        var conflicts = written.Conflicts.Count > 0;
        var code = conflicts ? Conflicts(written.Conflicts, plan.Protected) : await BuildAsync(plan, written, options, ct);
        if (conflicts && UpgradeReport.Write(plan, written, null) is { } conflictReport)
        {
            terminal.Info($"  report    {Path.GetRelativePath(plan.Root, conflictReport)} (not in git)");
        }
        if (!conflicts && plan.Next.Upgrade is { } upgrade)
        {
            // Conflicts keep the upgrade open: the command's own line names what is left and how the upgrade goes on.
            terminal.Info((options.Part is not null, code) switch
            {
                (true, _) => $"A part of the upgrade to {upgrade.To} is written: commit it, then the next part, dotskit upgrade.",
                (_, ExitCode.Done) => $"A part of the upgrade to {upgrade.To} is written; the tool commits it and takes the next part.",
                _ => $"A part of the upgrade to {upgrade.To} is written, and the build fails: fix the build, commit the part, then dotskit upgrade --continue takes the next part.",
            });
        }

        return (code, true);
    }

    /// <summary>
    /// Whether the node's merge is in the tree already, so the write must not merge again (ADR-010): the journal of a
    /// run that came back through <c>--continue</c> holds Adapting (after a conflict, entered by the command) or
    /// Checking (after a pause). Merging is the state of a node whose merge is this write's own; no journal is a run
    /// that has none, as a new solution.
    /// </summary>
    private static bool MergeStands(string root) =>
        StoredPlan.Load(root) is { State: RunState.Adapting or RunState.Checking };

    /// <summary>
    /// A person's word on a repair the build's errors only suggest (ADR-010): the repair that reads the text - a using a
    /// moved type needs, a reference its project needs - is certain and is written without asking, while the one the
    /// errors lead to is a derivation, and the tool asks before it edits the team's code. Without someone to answer the
    /// run pauses, and <c>--yes</c> agrees to nothing here: it writes the plan, never a guess at the code.
    /// </summary>
    private bool Agree(IReadOnlyList<Repair> repairs)
    {
        if (!terminal.CanAsk)
        {
            terminal.Info("The build fails and the repair of that is a derivation, with no one here to agree to it: the plan is written, the code is not. "
                + "Fix the build and commit what the fix needs, then dotskit upgrade --continue takes the part again.");
            return false;
        }

        foreach (var repair in repairs)
        {
            terminal.Info($"  {repair}");
        }

        return terminal.Confirm($"Repair {repairs.Count} place(s) the build's errors point to?");
    }

    /// <summary>
    /// Each round of the compensation queue as its own commit (ADR-010): a repair is written with the build that follows
    /// it, then committed, so a revert of one round leaves the rounds before it in place and the next round is taken from
    /// what this one wrote. A tree git does not hold keeps the rounds in the working tree, for the part's own commit.
    /// </summary>
    private async Task CommitRound(string root, IReadOnlyList<Repair> repairs, int round, CancellationToken ct)
    {
        if (!await git.IsRepositoryAsync(root, ct))
        {
            return;
        }

        await git.CommitAsync(root, $"dotskit: the repair of what the template moved, round {round + 1}: {repairs.Count} place(s)", ct);
    }

    /// <summary>The usings and references a repair changed, by project, so the team sees where the template's moves reached its code.</summary>
    private void ShowRepairs(string when, IReadOnlyList<Repair> repairs)
    {
        if (repairs.Count == 0)
        {
            return;
        }

        terminal.Info($"Written; {repairs.Count} usings and references changed {when}, by project:");
        foreach (var line in RepairReport.ByProject(repairs))
        {
            terminal.Info(line);
        }
    }

    /// <summary>
    /// The files left in conflict, each with what the registry says about it when it says anything (ADR-010): the reason
    /// it is on the list and whether <c>--force</c> could have taken it. A person deciding a conflict of a global file is
    /// told what the file reaches, which the diff alone does not show.
    /// </summary>
    private ExitCode Conflicts(IReadOnlyList<string> conflicts, IReadOnlyDictionary<string, ProtectedFile>? registry)
    {
        terminal.Info($"Merged by git, not committed; {conflicts.Count} file(s) in conflict:");
        foreach (var path in conflicts)
        {
            terminal.Info($"  {path}");
            if (registry?.GetValueOrDefault(path) is { } entry)
            {
                terminal.Info($"            {entry.Class.ToString().ToLowerInvariant()}, {entry.Rationale}");
            }
        }

        terminal.Info("Resolve them in the IDE or with git mergetool, then git commit and dotnet build; git merge --abort undoes the merge.");
        return ExitCode.Conflicts;
    }

    private async Task<ExitCode> BuildAsync(Plan plan, WriteResult written, Options options, CancellationToken ct)
    {
        // A node the registry gives no gate to is merged and committed alone (ADR-010): no build stands before the next
        // node, and a break it brings is the next node's to name - or the finish's, which is always checked.
        // The node's files are merged and adapted; the check begins (ADR-010). Its outcome decides the state after it - a
        // commit, a compensation, or the advice that ends in a pause - so the state is written before the build starts.
        // A run resumed from a pause already stands in Checking: the entry of a state into itself is no transition.
        if (StoredPlan.Load(plan.Root) is { State: not RunState.Checking } journal)
        {
            journal.At(RunState.Checking, mayEnterFromOutside: true).Write(plan.Root);
        }
        var code = await CheckAsync(plan, written, options, ct);
        if (code != ExitCode.Done)
        {
            // Neither knowledge nor inference covers what is left: the advice has been printed, and the run stands still.
            StoredPlan.Load(plan.Root)?.At(RunState.Advising, mayEnterFromOutside: false).Write(plan.Root);
        }

        return code;
    }

    private async Task<ExitCode> CheckAsync(Plan plan, WriteResult written, Options options, CancellationToken ct)
    {
        if (options.NoBuild || !plan.NodeGated)
        {
            terminal.Info(plan.NodeGated
                ? "Written; the build is skipped by --no-build."
                : "Written; no file of this node carries a gate in the registry, so the next node starts without a build.");
            return ExitCode.Done;
        }

        RepairResult result;
        try
        {
            var first = await builder.BuildAsync(plan.Root, ct);
            // The node's strategy decides whether a red check has a compensation (ADR-010): None or Never is a stub
            // by design - the run goes to the advice rather than inventing a repair the class does not have. An
            // ordinary node (no registry file) and a node whose class has a repair keep the inference by the types' index.
            var stub = plan.NodeCompensation is Compensation.None or Compensation.Never;
            result = first.Code != 0 && plan.Types is not null && !stub
                ? await repair.RunAsync(plan.Root, plan.Types, first, ct, plan.Ignore?.Held, Agree,
                    (repairs, round) => CommitRound(plan.Root, repairs, round, ct))
                : new(first, [], null);
        }
        catch (OperationCanceledException)
        {
            terminal.Info("Written; the build was cancelled: run dotnet build to check the solution.");
            return ExitCode.Failed;
        }
        ShowRepairs("by the errors of the build, for the types the template moved", result.Applied);

        // What the repair could not do, one line each: a folder holding two projects, rounds that ran out. Printed
        // before the errors, so a person knows which files the tool left alone and why. The repair is one instance for
        // the whole run, so the notes are taken and cleared here - each check prints its own, not the run's total.
        var notes = repair.Notes.Distinct(StringComparer.Ordinal).ToList();
        repair.Notes.Clear();
        foreach (var note in notes)
        {
            terminal.Info($"Written; the repair left this to you: {note}");
        }

        if (result.Stopped is { } why)
        {
            terminal.Info($"Written; the repair of references stopped: {why}");
        }

        var build = result.Build;
        if (UpgradeReport.Write(plan, written, build) is { } reportPath)
        {
            terminal.Info($"  report    {Path.GetRelativePath(plan.Root, reportPath)} (not in git)");
        }

        if (build.Code == 0)
        {
            terminal.Info("Written; the solution builds.");
            return ExitCode.Done;
        }

        // A stage may hold several registry files at once, each with its own reach: a red build names them, so a person
        // looks there first instead of guessing where the break came from (ADR-010).
        if (plan.Protected is { Count: > 0 } wide)
        {
            terminal.Info($"This stage holds {wide.Count} file(s) with a wide blast radius, and the break may come from them:");
            foreach (var (path, entry) in wide.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                terminal.Info($"  {path}: {entry.Class.ToString().ToLowerInvariant()} - {entry.Rationale}");
            }
        }

        terminal.Info("Written; the build fails, by project:");
        foreach (var line in BuildErrors.ByProject(build.Output))
        {
            terminal.Info(line);
        }

        // The last step before the run stands still (ADR-010, 2e): what neither knowledge nor inference covers is said as
        // a known hint, and an error the set does not know prints nothing rather than a guess.
        foreach (var advice in Advice.Of(build))
        {
            terminal.Info($"Advice: {advice}");
        }

        return ExitCode.Failed;
    }
}
