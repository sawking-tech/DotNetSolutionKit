namespace DotsKit.Core.Planning;

/// <summary>
/// Reads and persists the branch-scoped <see cref="StoredPlan"/> for an upgrade in progress.
/// Abstracted behind an interface so saga and planning logic can be tested without touching the file system.
/// </summary>
internal interface IPlanStore
{
    StoredPlan? Load(string root);

    void Save(string root, StoredPlan plan);

    void Remove(string root);
}

internal sealed class FileSystemPlanStore : IPlanStore
{
    public StoredPlan? Load(string root) => StoredPlan.Load(root);

    public void Save(string root, StoredPlan plan) => plan.Write(root);

    public void Remove(string root) => StoredPlan.Remove(root);
}
