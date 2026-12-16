using System.Text.RegularExpressions;
using DotsKit.Core.Planning;

namespace DotsKit.Solutions;

/// <summary>
/// The parts the shared code references, read from the ProjectReference items of the projects: the order of an
/// upgrade a part at a time puts a part before those that use it (<see cref="UpgradeParts.Nodes"/>). Every project
/// that is a part is read, whatever its folder is called; a service's projects are its node's children and merge
/// with it, and the references they name still order their service's node against the others - a service the
/// project of another service uses comes before that one, from the same .csproj lines every other edge comes from.
/// A solution file is no part here: it states the graph, it does not order the projects of one.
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
        return files.Where(f => f.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase) && PartOf(f, map) is not null)
            .GroupBy(f => PartOf(f, map)!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.SelectMany(f => ReferencedParts(root, f, map)).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    /// <summary>The part a project orders: its service when the project sits under src/services - the references
    /// its projects name order the services among themselves - else the project's own part, as the shared code's is.
    /// One reading, the map's: the structure already names a service's files after the service.</summary>
    private static string? PartOf(string project, PartMap map) => map.ModuleOf(project);

    /// <summary>The projects each project references, each as its own folder: the graph a node's children order by,
    /// the solution file's own word read from the same lines every other edge comes from (ADR-010, Split.Graph).</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> Projects(string root, IEnumerable<string> files)
    {
        return files.Where(f => f.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .GroupBy(FolderOf, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlySet<string>)g.SelectMany(f => ReferencedFolders(root, f)).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);
    }

    private static IEnumerable<string> ReferencedFolders(string root, string project) =>
        Reference().Matches(File.ReadAllText(Path.Combine(root, project)))
            .Select(m => Path.GetFullPath(Path.Combine(root, Path.GetDirectoryName(project)!, m.Groups["path"].Value.Replace('\\', '/'))))
            .Select(full => Path.GetRelativePath(root, full).Replace('\\', '/'))
            .Select(FolderOf);

    private static string FolderOf(string path) =>
        path.LastIndexOf('/') is >= 0 and var slash ? path[..slash] : "";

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
            .Select(full => PartOf(Path.GetRelativePath(root, full).Replace('\\', '/'), map))
            .OfType<string>();
}
