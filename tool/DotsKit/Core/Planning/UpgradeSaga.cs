namespace DotsKit.Core.Planning;

/// <summary>
/// Single owner of the upgrade state machine (ADR-010): centralizes every <see cref="RunState"/> transition
/// and keeps the branch-scoped <see cref="StoredPlan"/> and <see cref="Manifest"/> synchronized.
/// </summary>
internal interface IUpgradeSaga
{
    StoredPlan? LoadPlan(string root);

    void EnsurePlanSaved(string root, StoredPlan? plan, bool overwrite = false);

    void RemovePlan(string root);

    bool IsMergeStanding(string root);

    void EnterNode(string root, string part, UpgradeInProgress upgrade);

    void MarkAdapted(string root);

    void BeginCheck(string root);

    void MarkAdvising(string root);

    void EnterResumeCheck(string root, string paused);

    void PauseAfterFailedResume(string root);

    void MarkConflicted(string root, string part);

    void PauseOnGate(string root, Manifest current, UpgradeInProgress upgrade, string part, IReadOnlyList<string> all);

    void MarkCommitted(string root, string part);
}

internal sealed class UpgradeSaga(IPlanStore planStore, IManifestStore manifestStore) : IUpgradeSaga
{
    public StoredPlan? LoadPlan(string root) => planStore.Load(root);

    public void EnsurePlanSaved(string root, StoredPlan? plan, bool overwrite = false)
    {
        if (plan is null)
        {
            return;
        }

        if (!overwrite && planStore.Load(root) is { } existing && existing.To == plan.To)
        {
            return;
        }

        planStore.Save(root, plan);
    }

    public void RemovePlan(string root) => planStore.Remove(root);

    /// <summary>
    /// Whether the node's merge is in the tree already, so the write must not merge again (ADR-010): the journal of a
    /// run that came back through <c>--continue</c> holds Adapting (after a conflict) or Checking (after a pause).
    /// </summary>
    public bool IsMergeStanding(string root) =>
        planStore.Load(root) is { State: RunState.Adapting or RunState.Checking };

    public void EnterNode(string root, string part, UpgradeInProgress upgrade)
    {
        var entering = planStore.Load(root);
        var resumed = entering is { State: RunState.Checking } && part == upgrade.PausedOnGate;
        if (entering is { State: RunState.Conflicted })
        {
            // A journal read from the manifest's flags names no node for a conflict (StoredPlan.Migrated): the part this
            // run takes is the one the conflict was left in, and --continue adapts it rather than merging it again.
            planStore.Save(root, entering.At(RunState.Adapting, entering.Node ?? part, mayEnterFromOutside: true));
            return;
        }

        if (resumed || entering is null)
        {
            return;
        }

        // A journal in Checking of a node the manifest already marks done means the process died after the build passed
        // and before Committed was written: advance to Committed, then enter Merging of the next node.
        var completing = entering is { State: RunState.Checking, Node: { } held } && upgrade.Done.Contains(held) ? entering : null;
        var stands = entering is { Node: { } same } && string.Equals(same, part, StringComparison.Ordinal)
            && completing is null
            && entering.State is RunState.Merging or RunState.Adapting or RunState.Checking or RunState.Advising;
        if (completing is { } done)
        {
            planStore.Save(root, done.At(RunState.Committed, done.Node, mayEnterFromOutside: false)
                .At(RunState.Merging, part, mayEnterFromOutside: false));
        }
        else if (!stands)
        {
            planStore.Save(root, entering.At(RunState.Merging, part, mayEnterFromOutside: true));
        }
    }

    public void MarkAdapted(string root)
    {
        if (planStore.Load(root) is { State: RunState.Merging } journal)
        {
            planStore.Save(root, journal.At(RunState.Adapting, mayEnterFromOutside: true));
        }
    }

    public void BeginCheck(string root)
    {
        if (planStore.Load(root) is { State: not RunState.Checking } journal)
        {
            planStore.Save(root, journal.At(RunState.Checking, mayEnterFromOutside: true));
        }
    }

    public void MarkAdvising(string root)
    {
        if (planStore.Load(root) is { } journal)
        {
            planStore.Save(root, journal.At(RunState.Advising, mayEnterFromOutside: false));
        }
    }

    public void EnterResumeCheck(string root, string paused)
    {
        if (planStore.Load(root) is { State: RunState.PausedOnGate } entered)
        {
            planStore.Save(root, entered.At(RunState.Checking, paused, mayEnterFromOutside: true));
        }
    }

    public void PauseAfterFailedResume(string root)
    {
        if (planStore.Load(root) is { } journal)
        {
            planStore.Save(root, journal.At(RunState.Advising, mayEnterFromOutside: false)
                .At(RunState.PausedOnGate, mayEnterFromOutside: false));
        }
    }

    public void MarkConflicted(string root, string part)
    {
        if (planStore.Load(root) is { } journal)
        {
            planStore.Save(root, journal.At(RunState.Conflicted, part, mayEnterFromOutside: true));
        }
    }

    public void PauseOnGate(string root, Manifest current, UpgradeInProgress upgrade, string part, IReadOnlyList<string> all)
    {
        var paused = current.WithPausedOnGate(upgrade.To, part, all);
        manifestStore.Save(root, paused);
        if (planStore.Load(root) is { } journal)
        {
            planStore.Save(root, journal.At(RunState.PausedOnGate, part, mayEnterFromOutside: false));
        }
    }

    public void MarkCommitted(string root, string part)
    {
        if (planStore.Load(root) is { } journal)
        {
            planStore.Save(root, journal.At(RunState.Committed, part, mayEnterFromOutside: false));
        }
    }
}
