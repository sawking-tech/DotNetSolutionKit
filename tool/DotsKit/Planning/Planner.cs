using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Merging;
using DotsKit.Solutions;

namespace DotsKit.Planning;

/// <summary>
/// Builds a plan: what the template gave the solution (the base, from the current manifest), what it gives now
/// (from the next one), and git's merge of the two with the solution's own files. The plan is assembled by
/// <see cref="PlanBuilder"/> in the steps the engine's page names; this class only feeds it the services and inputs.
/// </summary>
internal interface IPlanner
{
    Task<Plan> BuildAsync(string root, Manifest? current, Manifest next, MergeMode mode, CancellationToken ct, PartStep? step = null, bool readPlan = false);
}

internal sealed class Planner(IStaging staging, ISolutionProjects projects, IRenames renames, IIgnoredFiles ignored, ReferenceRepair repair,
    IIgnoreRules rules, IStyleFormat style, IGitPatterns patterns) : IPlanner
{
    /// <param name="root">The solution's root, or the folder a new solution is made in.</param>
    /// <param name="current">The solution's manifest; null when there is no solution yet, and the base is empty.</param>
    /// <param name="next">The manifest the solution will have.</param>
    /// <param name="mode">How git merges: whether a conflict takes the template's side, and how a conflict is marked.</param>
    /// <param name="ct">Cancels the plan.</param>
    /// <param name="step">
    /// A step of an upgrade a part at a time: the base takes the next output of the parts merged before, the target
    /// that and this part; null for the whole upgrade.
    /// </param>
    /// <param name="readPlan">
    /// Whether the plan file of an upgrade in progress is the plan of this run. A run that starts an upgrade derives its
    /// own; a file of an upgrade that is over, or one a <c>git reset --hard</c> rolled back, is not read.
    /// </param>
    public async Task<Plan> BuildAsync(string root, Manifest? current, Manifest next, MergeMode mode, CancellationToken ct, PartStep? step = null, bool readPlan = false)
    {
        var builder = new PlanBuilder(staging, projects, renames, ignored, repair, rules, style, patterns, root, current, next, mode, step, ct, readPlan);
        await builder.From();
        await builder.To();
        await builder.WithRegistry();
        // Split derives the nodes and their order together: the reference graph is what orders them (ADR-010), so a
        // step of its own would have nothing left to name.
        await builder.Split();
        await builder.Covered();
        return await builder.Build();
    }
}
