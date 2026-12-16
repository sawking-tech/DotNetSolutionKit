using DotsKit.Ignoring;
using DotsKit.Merging;
using DotsKit.Solutions;

namespace DotsKit.Core.Planning;

/// <summary>What a command will do to a solution, shown before anything is written.</summary>
/// <param name="Root">The solution's root, where the changes go.</param>
/// <param name="Next">The manifest the solution will have.</param>
/// <param name="Changes">The files, All.sln aside: it changes by its projects, in <paramref name="Membership"/>.</param>
/// <param name="Membership">The projects All.sln gains and loses.</param>
/// <param name="Packages">What changes in the package versions and what the solution's policy holds, a line each.</param>
/// <param name="Types">Where the types of the template live in the next version and where the ones it moved went; null for a new solution.</param>
/// <param name="PreferTemplate">--force: git takes the template's side in a conflict.</param>
/// <param name="MarkBase">--conflict-style zdiff3: a conflict is marked with its base; plain is the default.</param>
/// <param name="ByGit">
/// The two outputs git merges into the solution (<see cref="GitTemplateMerge"/>); <paramref name="Changes"/> then names the
/// template's own changes. Null when the tool writes <paramref name="Changes"/> itself: a new solution in an empty folder.
/// </param>
/// <param name="OnConflicts">
/// The manifest written instead of <paramref name="Next"/> when the merge leaves conflicts: an upgrade a part at a
/// time keeps its in-flight part out of Done, so the manifest names only the parts whose merge is committed; the run
/// after the resolution takes the part again.
/// </param>
/// <param name="Parts">
/// Every part of an upgrade a part at a time in its order, from the solution and the template's next output together.
/// </param>
/// <param name="BaseTree">The template's output the solution came from, of this step.</param>
/// <param name="NextTree">The template's next output the solution is merged with: the change of its references from the base is the template's.</param>
/// <param name="Waiting">
/// The template's files of the parts an upgrade a part at a time has not merged yet, relative to the root: the repair
/// by the build's errors leaves them to their part.
/// </param>
/// <param name="Ignore">
/// What <c>.dotskitignore</c> holds at the version the plan goes to, and the pins it spends: the report shows both, and
/// the write returns the file for the review.
/// </param>
/// <param name="Formatted">The files the style pass laid out, for the report of the upgrade.</param>
/// <param name="From">The version of the template the solution came from; null for a new solution.</param>
/// <param name="NodeGated">
/// Whether the node this plan merges ends with a check (ADR-010): a node holding a file the registry gives a gate is
/// checked and must pass before the next node; a node with no such file is merged, committed and the next one starts.
/// The whole-upgrade plan and a new solution are gated: nothing there says which node a change belongs to.
/// </param>
/// <param name="Stored">
/// The plan of the upgrade as the run derived it, written beside the manifest in the same transaction: the nodes of
/// every part and the state the run is in, read back by every later run of the same upgrade (ADR-010). Null for a plan
/// that is no upgrade a part at a time, whose journal is the manifest alone.
/// </param>
/// <param name="NodeCompensation">
/// What may be done when this node's registry files are left broken (ADR-010, the strategy of their class): the
/// strictest answer of the entries the node holds. Null when the node holds no registry file - an ordinary node,
/// where the build decides and the inference by the types' index still runs. None or Never is a stub by design: the
/// run goes to the advice rather than inventing a repair the class does not have.
/// </param>
/// <param name="Protected">
/// The entries of the registry (ADR-010) that answer a file this plan touches, each path to its entry: what the report
/// says about a file with a wide blast radius, and what <c>--force</c> stops at.
/// </param>
internal sealed record Plan(string Root, Manifest Next, IReadOnlyList<Change> Changes, MembershipChange Membership, IReadOnlyList<string>? Packages = null,
    TypeMap? Types = null, (TemplateCommit Base, TemplateCommit Next)? ByGit = null, bool PreferTemplate = false, bool MarkBase = false,
    Manifest? OnConflicts = null, IReadOnlyList<string>? Parts = null, IReadOnlySet<string>? Waiting = null, string? BaseTree = null,
    string? NextTree = null, IgnoreDecision? Ignore = null, int Formatted = 0, string? From = null,
    IReadOnlyDictionary<string, ProtectedFile>? Protected = null, bool NodeGated = true, StoredPlan? Stored = null,
    Compensation? NodeCompensation = null)
{
    /// <summary>The manifest the solution has once the plan is written, by whether the merge left conflicts.</summary>
    public Manifest Written(bool conflicts) => conflicts && OnConflicts is { } open ? open : Next;

    /// <summary>
    /// Whether the node at <paramref name="at"/> is checked before the next one starts (ADR-010): a node closes with
    /// one adaptation, one build and one commit, and the node that finishes the upgrade is checked whatever its files
    /// say - a break is named while the upgrade is still in the person's hands. The others follow their files' gates.
    /// </summary>
    public static bool GatedOfNodeAt(int at, IReadOnlyList<bool> gates) =>
        at >= 0 && (at == gates.Count - 1 || gates[at]);
}
