using DotsKit.Io;

namespace DotsKit.Solutions;

/// <summary>
/// What a repair needs of a solution before the build speaks: the home of every public type of it, the parts each
/// part references, and the solution's files. Read once at the start of a repair, not in every round: a round's
/// repairs add the very references the next round's cycle check must see, and those are added to the graph in
/// memory instead of reading the tree again.
/// </summary>
internal sealed record SolutionTypes(TypeIndex Index, IReadOnlyDictionary<string, IReadOnlySet<string>> Graph, IReadOnlyList<string> Files);

/// <summary>
/// The types of the solution a repair decides by (ADR-010, the inferred compensation). The repair takes them as data
/// through this seam, so its decisions are tested without a tree; the disk reading lives behind the one class that
/// does it.
/// </summary>
internal interface ISolutionTypes
{
    /// <param name="root">The solution's root.</param>
    SolutionTypes Of(string root);
}

/// <summary>Reads the solution from its tree: the index of its types and the graph of its parts' references.</summary>
internal sealed class SolutionTypesOnDisk : ISolutionTypes
{
    public SolutionTypes Of(string root)
    {
        var files = Folders.RelativeFiles(root).ToList();
        return new(TypeIndex.Read(root), PartReferences.Read(root, files), files);
    }
}

/// <summary>
/// The graph a repair decides by, with the references the rounds before it wrote: a round's repair is a
/// <see cref="AddReference"/>, and the next round's cycle check must see the edge it makes without reading the tree
/// again. The keys are the relative paths the graph already holds.
/// </summary>
internal static class SolutionGraph
{
    /// <param name="graph">The graph as the tree gave it.</param>
    /// <param name="repairs">The repairs a round made.</param>
    /// <param name="root">The solution's root.</param>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> With(
        IReadOnlyDictionary<string, IReadOnlySet<string>> graph, IEnumerable<Repair> repairs, string root)
    {
        var edges = repairs.OfType<AddReference>()
            .Select(r => (From: Relative(root, r.Project), To: Relative(root, r.Referenced)))
            .ToList();
        if (edges.Count == 0)
        {
            return graph;
        }

        var grown = graph.ToDictionary(kv => kv.Key, kv => kv.Value.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var (from, to) in edges)
        {
            (grown.TryGetValue(from, out var set) ? set : grown[from] = new HashSet<string>(StringComparer.Ordinal)).Add(to);
        }

        return grown.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<string>)kv.Value, StringComparer.Ordinal);
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
