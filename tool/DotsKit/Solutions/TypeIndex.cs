using System.Text.RegularExpressions;

namespace DotsKit.Solutions;

/// <summary>Where a public type of the template lives: its project, relative to the solution's root, and its namespace.</summary>
internal sealed record TypeHome(string Name, string Namespace, string Project);

/// <summary>
/// Where each public type of a generated tree lives. Taken from the tree the template generates for a version, so
/// it serves an upgrade to any version and is neither shipped nor written by hand (#117). Read by patterns, not by
/// a compiler: the template declares a type on a line of its own under a namespace of the file.
/// </summary>
internal sealed partial class TypeIndex
{
    private readonly Dictionary<string, List<TypeHome>> byName;
    private readonly Dictionary<string, List<TypeHome>> byNamespace;

    private TypeIndex(IEnumerable<TypeHome> types)
    {
        var unique = types.Distinct().ToList();
        byName = unique
            .GroupBy(t => t.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        byNamespace = unique
            .GroupBy(t => t.Namespace, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
    }

    [GeneratedRegex(@"^\s*namespace\s+(?<name>[\w.]+)\s*[;{]?\s*$", RegexOptions.Multiline)]
    private static partial Regex Namespace();

    [GeneratedRegex(@"^\s*public\s+(?:(?:static|sealed|abstract|partial|readonly|ref|unsafe|new)\s+)*(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(?<name>\w+)", RegexOptions.Multiline)]
    private static partial Regex PublicType();

    /// <summary>The types of every project under <paramref name="root"/>, build output and git left out.</summary>
    public static TypeIndex Read(string root)
    {
        var files = Io.Folders.FilesOf(root).ToList();
        var projects = files
            .Where(p => p.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var folders = projects.Select(Path.GetDirectoryName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byFolder = projects.ToLookup(p => Path.GetDirectoryName(p), p => Relative(root, p), StringComparer.OrdinalIgnoreCase);
        return Of(files
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(file => (Owner: OwnerOf(file, folders), File: file))
            .Where(x => x.Owner is not null)
            .SelectMany(x =>
            {
                var text = File.ReadAllText(x.File);
                return byFolder[x.Owner].Select(project => (project, text));
            }));
    }

    /// <summary>An extension method reads as a name the repair can follow the way it follows a type: <c>public static X Name(this ...)</c>.</summary>
    [GeneratedRegex(@"^\s*public\s+static\s+(?:async\s+)?(?!class\s|partial\s+class\s)[\w.<>,\[\]?\s]+?\s+(?<name>\w+)(?:<[^>()]+>)?\s*\(\s*this\s+", RegexOptions.Multiline)]
    private static partial Regex ExtensionMethod();

    /// <summary>The index of sources given as the project each belongs to and its text.</summary>
    public static TypeIndex Of(IEnumerable<(string Project, string Text)> sources) =>
        new(sources.SelectMany(s => TypesOf(s.Project, s.Text)));

    /// <summary>Every home of a type of this name: none when the template has no such type, more when the name is taken twice.</summary>
    public IReadOnlyList<TypeHome> Find(string name) => byName.TryGetValue(name, out var homes) ? homes : [];

    /// <summary>The projects a namespace is declared in, each with one of its types: a namespace a build cannot
    /// see is answered by the project that declares it, the same way a type not found is (ADR-010, the inferred
    /// compensation). None when no source of the solution declares it - a namespace of a package.</summary>
    public IReadOnlyList<TypeHome> Namespace(string name) =>
        byNamespace.TryGetValue(name, out var homes)
            ? [.. homes.DistinctBy(h => h.Project, StringComparer.OrdinalIgnoreCase)]
            : [];

    public IEnumerable<TypeHome> All => byName.Values.SelectMany(h => h);

    private static IEnumerable<TypeHome> TypesOf(string project, string text)
    {
        if (Namespace().Match(text) is not { Success: true } ns)
        {
            return [];
        }

        return PublicType().Matches(text).Select(m => new TypeHome(m.Groups["name"].Value, ns.Groups["name"].Value, project))
            .Concat(ExtensionMethod().Matches(text).Select(m => new TypeHome(m.Groups["name"].Value, ns.Groups["name"].Value, project)));
    }

    private static string? OwnerOf(string file, HashSet<string> projectFolders)
    {
        for (var dir = Path.GetDirectoryName(file); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (projectFolders.Contains(dir))
            {
                return dir;
            }
        }

        return null;
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
