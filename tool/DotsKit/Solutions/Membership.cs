namespace DotsKit.Solutions;

/// <param name="Add">Projects the template added since the base and this solution does not list; a project of the base the team took out stays out.</param>
/// <param name="Remove">Projects the template had and has no more, still listed; a project the team added itself is never removed.</param>
internal sealed record ProjectChange(IReadOnlyList<string> Add, IReadOnlyList<string> Remove)
{
    public bool IsEmpty => Add.Count == 0 && Remove.Count == 0;

    /// <summary>The three-way merge of a solution by its projects, the way a file is merged by its lines.</summary>
    public static ProjectChange Of(IReadOnlySet<string> solution, IReadOnlySet<string> @base, IReadOnlySet<string> next) =>
        new(
            [.. next.Where(p => !@base.Contains(p) && !solution.Contains(p)).Order(StringComparer.Ordinal)],
            [.. @base.Where(p => !next.Contains(p) && solution.Contains(p)).Order(StringComparer.Ordinal)]);
}

/// <summary>
/// The membership of every solution file the plan touches (ADR-010): a file of the <c>structural-aggregator</c> class
/// states a build graph, so the tool writes it by <c>dotnet sln</c> - the projects it lists change in parts of their
/// own, and no merge of its lines can keep two GUIDs apart. One entry per solution file, each in the path space of
/// that file: <c>All.sln</c> lists from <c>src/services</c>, the one of <c>src/common</c> lists from <c>src/common</c>,
/// a service's lists from its folder.
/// </summary>
internal sealed record MembershipChange(IReadOnlyList<SolutionMembership> Solutions)
{
    public static readonly MembershipChange None = new([]);

    public bool IsEmpty => Solutions.All(s => s.Change.IsEmpty);
}

/// <param name="SolutionFile">The solution file, relative to the root with forward slashes.</param>
/// <param name="Change">The projects that file gains and loses.</param>
internal sealed record SolutionMembership(string SolutionFile, ProjectChange Change);
