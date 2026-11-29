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

    private static IEnumerable<string> ReferencedParts(string root, string project, PartMap map) =>
        Reference().Matches(File.ReadAllText(Path.Combine(root, project)))
            .Select(m => Path.GetFullPath(Path.Combine(root, Path.GetDirectoryName(project)!, m.Groups["path"].Value.Replace('\\', '/'))))
            .Select(full => map.OrderablePartOf(Path.GetRelativePath(root, full).Replace('\\', '/')))
            .OfType<string>();
}
