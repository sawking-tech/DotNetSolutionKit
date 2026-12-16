using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;

namespace DotsKit.Core.Planning;

internal interface IPlanReport
{
    void Show(Plan plan);
}

/// <summary>Shows a plan before it is written: every file with what happens to it and why, the projects of All.sln, the manifest.</summary>
internal sealed class PlanReport(ITerminal terminal) : IPlanReport
{
    public void Show(Plan plan)
    {
        ShowFiles(plan.Changes);
        ShowMembership(plan);
        foreach (var line in plan.Packages ?? [])
        {
            terminal.Info($"  package   {line}");
        }

        ShowRules(plan.Ignore);
        ShowProtected(plan.Protected);
        ShowDeletions(plan.Changes);
        terminal.Info($"  manifest  {Layout.ManifestPath}");
        ShowCounts(plan.Changes);
    }

    /// <summary>
    /// The deletions the upgrade carries, said before anything is written: a file the team left unchanged is
    /// deleted with no conflict, so this line is the only place the fact is named before the errors of the build
    /// name it again. A file the team's code still needs, the person keeps - by resolving the conflict of its
    /// clone to their side, or by returning it beside the solution's own code after the merge.
    /// </summary>
    private void ShowDeletions(IReadOnlyList<Change> changes)
    {
        var deleted = changes.Where(c => c.Kind == ChangeKind.Delete).ToList();
        if (deleted.Count == 0)
        {
            return;
        }

        terminal.Info($"  deleted   {deleted.Count} file(s) the next version drops and the merge will take from the tree:"
            + " a file your code still needs you keep - take your side at the conflict, or return the file beside your own code after the merge.");
        foreach (var change in deleted.Where(c => c.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Path, StringComparer.Ordinal))
        {
            terminal.Info($"              {change.Path}");
        }
    }

    /// <summary>
    /// The files with a wide blast radius this plan touches (ADR-010): what the merge reaches beyond its own path, and
    /// whether <c>--force</c> may take it whole. A person sees why the file is on the list before answering, since the
    /// reason belongs to the file and the diff does not show it.
    /// </summary>
    private void ShowProtected(IReadOnlyDictionary<string, ProtectedFile>? files)
    {
        foreach (var (path, entry) in (files ?? new Dictionary<string, ProtectedFile>(StringComparer.Ordinal)).OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            terminal.Info($"  wide      {path}: {entry.Class.ToString().ToLowerInvariant()}{(entry.Gate ? ", checked" : "")}"
                + $"{(entry.AllowForce ? "" : ", --force stops here")} - {entry.Rationale}");
        }
    }

    /// <summary>
    /// What <c>.dotskitignore</c> holds and which pins the upgrade spends: a person sees the file the upgrade brings to
    /// the review, and the rules that stop holding at this version.
    /// </summary>
    private void ShowRules(IgnoreDecision? ignore)
    {
        if (ignore is null || (ignore.Held.Count == 0 && ignore.Spent.Count == 0))
        {
            return;
        }

        foreach (var path in ignore.Held.Order(StringComparer.Ordinal))
        {
            terminal.Info($"  ignored   {path}");
        }

        foreach (var rule in ignore.Spent)
        {
            terminal.Info($"  pin spent {rule.FilePath}:{rule.Line} {rule.Pattern} - the upgrade to {ignore.Version} passes its pin; the review after the merge says what becomes of it");
        }
    }

    /// <summary>Every file the plan touches, by kind: what is written is what was shown.</summary>
    private void ShowFiles(IReadOnlyList<Change> changes)
    {
        foreach (var change in changes.OrderBy(c => c.Kind).ThenBy(c => c.Path, StringComparer.Ordinal))
        {
            terminal.Info($"  {change.Kind,-8}  {change.Path}: {change.Reason}");
        }
    }

    private void ShowCounts(IReadOnlyList<Change> changes)
    {
        var counts = changes.GroupBy(c => c.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}");
        terminal.Info(changes.Count == 0 ? "No file changes." : string.Join(", ", counts));
    }

    private void ShowMembership(Plan plan)
    {
        // One line per project per solution file it enters or leaves: the report names the file, since a plan now
        // writes every solution of the structural-aggregator class, not All.sln alone (ADR-010).
        foreach (var (file, change) in plan.Membership.Solutions.Select(s => (s.SolutionFile, s.Change)))
        {
            foreach (var project in change.Add)
            {
                terminal.Info($"  {file}   + {project}");
            }

            foreach (var project in change.Remove)
            {
                terminal.Info($"  {file}   - {project}");
            }
        }
    }
}
