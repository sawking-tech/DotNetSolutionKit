using System.Text.RegularExpressions;
using DotsKit.Planning;

namespace DotsKit.Solutions;

/// <summary>
/// The parts the shared code references, read from the ProjectReference items of the projects: the order of an
/// upgrade a part at a time puts a part before those that use it (<see cref="UpgradeParts.Nodes"/>). Every project
/// that is a part is read, whatever its folder is called; a service's projects are its node's children and merge
/// with it, so they take no part in the order. A solution file is no part here: it states the graph, it does not
/// order the projects of one.
/// </summary>
internal static partial class PartReferences
{
    [GeneratedRegex(@"<ProjectReference\b[^>]*?\sInclude=""(?<path>[^""]+)""")]
    private static partial Regex Reference();

    /// <param name="root">The solution's root.</param>
    /// <param name="files">Its files, relative to the root.</param>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> Read(string root, IEnumerable<string> files)
    {
        var map = PartMap.Of(files);
        return files.Where(f => f.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase) && map.OrderablePartOf(f) is not null)
            .GroupBy(f => map.OrderablePartOf(f)!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.SelectMany(f => ReferencedParts(root, f, map)).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    /// <summary>
    /// The graph with the template's type moves added as edges: a project a type leaves goes after the one it goes
    /// to, so the type arrives before it leaves. A move the graph already orders the other way adds no edge - the
    /// structure's word stands (ADR-010), and two orders of one pair of parts would be a cycle of the tool's own
    /// making, not of the solution's.
    /// </summary>
    /// <param name="graph">The parts each part references, as <see cref="Read"/> gives them.</param>
    /// <param name="moves">Each move as the part a type leaves and the part it goes to.</param>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> WithMoves(
        IReadOnlyDictionary<string, IReadOnlySet<string>> graph, IEnumerable<(string From, string To)> moves)
    {
        var references = graph.ToDictionary(kv => kv.Key, kv => kv.Value.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        void Add(string part, string uses) =>
            (references.TryGetValue(part, out var set) ? set : references[part] = new HashSet<string>(StringComparer.Ordinal)).Add(uses);
        foreach (var (from, to) in moves.OrderBy(m => m.From, StringComparer.Ordinal).ThenBy(m => m.To, StringComparer.Ordinal))
        {
            if (from != to && !Reaches(references, to, from))
            {
                Add(from, to);
            }
        }

        return references.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<string>)kv.Value, StringComparer.Ordinal);
    }

    /// <summary>Whether <paramref name="from"/> reaches <paramref name="to"/> by the edges the references hold.</summary>
    private static bool Reaches(Dictionary<string, HashSet<string>> references, string from, string to)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            if (!references.TryGetValue(queue.Dequeue(), out var uses))
            {
                continue;
            }

            foreach (var use in uses)
            {
                if (use == to)
                {
                    return true;
                }

                if (seen.Add(use))
                {
                    queue.Enqueue(use);
                }
            }
        }

        return false;
    }

    private static IEnumerable<string> ReferencedParts(string root, string project, PartMap map) =>
        Reference().Matches(File.ReadAllText(Path.Combine(root, project)))
            .Select(m => Path.GetFullPath(Path.Combine(root, Path.GetDirectoryName(project)!, m.Groups["path"].Value.Replace('\\', '/'))))
            .Select(full => map.OrderablePartOf(Path.GetRelativePath(root, full).Replace('\\', '/')))
            .OfType<string>();
}
