using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Solutions;

namespace DotsKit.Core.Planning;

/// <summary>Cohesive set of infrastructure services required to assemble a <see cref="Plan"/>.</summary>
internal sealed record PlannerServices(
    IStaging Staging,
    IRenames Renames,
    IIgnoredFiles Ignored,
    IReferenceRepair Repair,
    IIgnoreRules Rules,
    IStyleFormat Style,
    IGitPatterns Patterns,
    IPlanStore PlanStore,
    IProtectedRegistryLoader RegistryLoader,
    IRunWorkspace? Workspace = null);

/// <summary>Immutable per-invocation inputs for building a single upgrade or scaffolding <see cref="Plan"/>.</summary>
internal sealed record PlanRequest(
    string Root,
    Manifest? Current,
    Manifest Next,
    MergeMode Mode,
    PartStep? Step = null,
    bool ReadPlan = false);

/// <summary>Factory creating a fresh <see cref="PlanBuilder"/> per planning operation.</summary>
internal interface IPlanBuilderFactory
{
    PlanBuilder Create(PlanRequest request, CancellationToken ct);
}

internal sealed class PlanBuilderFactory(PlannerServices services) : IPlanBuilderFactory
{
    public PlanBuilder Create(PlanRequest request, CancellationToken ct) =>
        new(services.Staging, services.Renames, services.Ignored, services.Repair, services.Rules,
            services.Style, services.Patterns, request.Root, request.Current, request.Next, request.Mode,
            request.Step, ct, request.ReadPlan, services.PlanStore, services.RegistryLoader, services.Workspace);
}
