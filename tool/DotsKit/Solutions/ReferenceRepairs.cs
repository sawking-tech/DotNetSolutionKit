using System.Text.RegularExpressions;

namespace DotsKit.Solutions;

/// <summary>A type of the template that the next version keeps in another project or namespace.</summary>
internal sealed record TypeMove(TypeHome From, TypeHome To);

/// <summary>
/// The types the template moved between the version a solution has and the one it goes to. A type is followed
/// inside its own area - a service, or the code the services share - so a service's copy of a type never leads to
/// another service's: in its own project first, else the only type of the name in the area. A type with two homes
/// there is not followed.
/// </summary>
internal sealed record TypeMap(IReadOnlyList<TypeMove> Moves, IReadOnlySet<string> NextNamespaces, IReadOnlySet<string>? Removed = null,
    IReadOnlySet<string>? DeadNamespaces = null)
{
    private static readonly IReadOnlySet<string> NoNames = new HashSet<string>(StringComparer.Ordinal);

    public static TypeMap Between(TypeIndex before, TypeIndex after) =>
        new([.. before.All.Select(t => (From: t, To: NextHomeOf(t, before, after))).Where(m => m.To is not null && m.To != m.From).Select(m => new TypeMove(m.From, m.To!))],
            after.All.Select(t => t.Namespace).ToHashSet(StringComparer.Ordinal),
            new HashSet<string>(before.All.Where(t => after.Find(t.Name).Count == 0).Select(t => t.Name), StringComparer.Ordinal),
            new HashSet<string>(
                before.All.Select(t => t.Namespace).Except(after.All.Select(t => t.Namespace)), StringComparer.Ordinal));

    /// <summary>
    /// The moves a step of an upgrade a part at a time follows: those that go to a merged project. The old files of
    /// a move leave when its target merges - the merge follows the rename - so a type whose new home is merged is
    /// gone from the old namespace even before the part the old files were in; the usings of a namespace a not yet
    /// followed move leaves stay until the move's target merges.
    /// </summary>
    /// <param name="merged">Whether a project, relative to the root, is in a part merged so far or in this one.</param>
    public TypeMap Within(Func<string, bool> merged)
    {
        var waiting = Moves.Where(m => !merged(m.To.Project)).ToList();
        return waiting.Count == 0
            ? this
            : new([.. Moves.Except(waiting)], NextNamespaces.Union(waiting.Select(m => m.From.Namespace)).ToHashSet(StringComparer.Ordinal), Removed, DeadNamespaces);
    }

    /// <summary>Whether the template deleted the type of this name: the base had it, the next has none.</summary>
    public bool RemovedByName(string name) => (Removed ?? NoNames).Contains(name);

    /// <summary>Whether the template gave the namespace up: the base output declared it, the next declares it not.</summary>
    public bool GaveUp(string ns) => (DeadNamespaces ?? NoNames).Contains(ns);

    /// <summary>The service folder a project is in, or null for the code the services share.</summary>
    public static string? AreaOf(string project) => Layout.ServiceFolderOf(project);

    /// <summary>The moves out of a namespace the next version no longer has.</summary>
    public IEnumerable<TypeMove> OutOf(string ns) =>
        NextNamespaces.Contains(ns) ? [] : Moves.Where(m => m.From.Namespace == ns);

    private static TypeHome? NextHomeOf(TypeHome type, TypeIndex before, TypeIndex after)
    {
        // A home the base had already is a namesake, not where this type went: beside it the type was deleted.
        var had = before.Find(type.Name).ToHashSet();
        var area = after.Find(type.Name).Where(h => AreaOf(h.Project) == AreaOf(type.Project) && (h == type || !had.Contains(h))).ToList();
        var own = area.Where(h => h.Project == type.Project).ToList();
        return own is [var same] ? same : area is [var only] ? only : null;
    }
}

/// <summary>A C# file of the solution: its path, its project, the namespaces it has a using of and those it declares, and its text.</summary>
internal sealed record SourceFile(string File, string Project, IReadOnlyList<string> Usings, IReadOnlyList<string> Declares, string Text = "");

/// <summary>A change to the team's code that a type of the template moving to another project or namespace asks for.</summary>
internal abstract record Repair;

/// <summary>A project references the project a type it uses lives in now; both full paths.</summary>
internal sealed record AddReference(string Project, string Referenced) : Repair;

/// <summary>A project of the template drops a reference to another the template no longer has it reference; both full paths.</summary>
internal sealed record RemoveReference(string Project, string Referenced) : Repair;

/// <summary>A project gives the version of a package to the central file and drops it, or keeps it as VersionOverride when the central file has another (Kept); full paths.</summary>
internal sealed record CentralizeVersion(string Project, string Package, string Version, string Central, string? Kept = null) : Repair;

/// <summary>A file takes the namespace a type it uses lives in now.</summary>
internal sealed record AddUsing(string File, string Namespace) : Repair;

/// <summary>A file's using of a namespace the template gave up becomes the usings of the namespaces its types went to.</summary>
internal sealed record ReplaceUsing(string File, string Namespace, string With) : Repair;

/// <summary>A file names a type the template moved by its full name: <c>Namespace.Type</c> becomes <c>With.Type</c>.</summary>
internal sealed record ReplaceQualified(string File, string Namespace, string Type, string With) : Repair;

/// <summary>
/// Decides the repairs from the errors of a build: a using of a namespace the template gave up is replaced by where
/// its types went; a type not found that the template moved gets its namespace used and its project referenced.
/// Only the moves of the file's own area and of the shared code count, so a service never gets a using or a
/// reference of another service; a type the template did not move is left to a person.
/// </summary>
internal static partial class ReferenceRepairs
{
    private const string TypeNotFound = "CS0246";
    private const string NotInNamespace = "CS0234";

    /// <summary>A name used in a body that does not resolve: MSBuild writes CS0103, while a signature writes CS0246.</summary>
    private const string NameNotInContext = "CS0103";

    /// <summary>An extension method no receiver type has: MSBuild names the receiver first, the method second.</summary>
    private const string NoExtensionMethod = "CS1061";

    /// <summary>A name MSBuild quotes in an error: single quotes in English, double in other locales; the generics follow.</summary>
    [GeneratedRegex(@"['""](?<name>[\w.]+)(<[^'""]*>)?['""]")]
    private static partial Regex QuotedName();

    /// <param name="errors">The errors of the build that failed.</param>
    /// <param name="map">The types the template moved between the solution's version and the next.</param>
    /// <param name="root">The solution's root, the paths of the projects are relative to.</param>
    /// <param name="textOf">The text of a file: the usings are read from it, and a destination counts when it names the type.</param>
    public static IReadOnlyList<Repair> Decide(IEnumerable<BuildError> errors, TypeMap map, string root, Func<string, string> textOf) =>
        errors.SelectMany(e => Of(e, map, root, textOf)).Distinct().ToList();

    /// <summary>
    /// The usings that name a namespace the template gave up, decided from the text with no build: what the build
    /// would report first as CS0234. A namespace the solution's own code still declares holds the team's types, and
    /// its usings are left to the build.
    /// </summary>
    public static IReadOnlyList<Repair> FromText(IEnumerable<SourceFile> files, TypeMap map, string root)
    {
        var all = files.ToList();
        var declared = all.SelectMany(f => f.Declares).ToHashSet(StringComparer.Ordinal);
        return all.SelectMany(f => f.Usings
                .Where(u => !declared.Contains(u))
                .Select(u => (Using: u, Moves: map.OutOf(u).Where(m => Reaches(TypeMap.AreaOf(Relative(root, f.Project)), m.To)).ToList()))
                .Where(g => g.Moves.Count > 0)
                .SelectMany(g => ForGivenUp(f.File, f.Project, g.Using, g.Moves, root, f.Text))
                .Concat(ForFullNames(f, map, root)))
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// The full names of the types the template moved to another namespace, as the file writes them: each becomes
    /// the type's new namespace, and the project gets its project. A move within one namespace changes no name.
    /// </summary>
    private static IEnumerable<Repair> ForFullNames(SourceFile file, TypeMap map, string root) =>
        map.Moves
            .Where(m => m.From.Namespace != m.To.Namespace && Reaches(TypeMap.AreaOf(Relative(root, file.Project)), m.To)
                && QualifiedNames.Names(file.Text, m.From.Namespace, m.From.Name))
            .SelectMany(m => (IEnumerable<Repair>)[new ReplaceQualified(file.File, m.From.Namespace, m.From.Name, m.To.Namespace),
                .. References(file.Project, [m.To.Project], root)]);

    private static IEnumerable<Repair> Of(BuildError error, TypeMap map, string root, Func<string, string> textOf)
    {
        if (error.Code is not (TypeNotFound or NotInNamespace or NameNotInContext or NoExtensionMethod))
        {
            return [];
        }

        // MSBuild writes the message in the locale of its machine: the type is the first quoted name, its namespace the second.
        var quoted = QuotedName().Matches(error.Message);
        if (quoted.Count == 0)
        {
            return [];
        }

        var area = TypeMap.AreaOf(Relative(root, error.Project));
        var name = error.Code == NoExtensionMethod
            ? quoted.Count > 1 ? quoted[1].Groups["name"].Value : quoted[0].Groups["name"].Value
            : quoted[0].Groups["name"].Value;
        var missing = quoted.Count > 1 && error.Code != NoExtensionMethod ? $"{quoted[1].Groups["name"].Value}.{name}" : name;
        var text = textOf(error.File);
        var usings = UsingLines.Of(text);
        var given = usings
            .Where(u => u == missing || u.StartsWith(missing + ".", StringComparison.Ordinal))
            .Select(u => (Using: u, Moves: map.OutOf(u).Where(mv => Reaches(area, mv.To)).ToList()))
            .Where(g => g.Moves.Count > 0)
            .ToList();
        if (given.Count > 0)
        {
            return given.SelectMany(g => ForGivenUp(error.File, error.Project, g.Using, g.Moves, root, text));
        }

        return error.Code == NotInNamespace ? [] : ForType(error, name, area, map, usings, UsingLines.Declared(text), root);
    }

    /// <summary>
    /// The destinations of the types the file names: a namespace whose types went apart must not bring the file the
    /// usings and its project the references of types it does not use - a reference to the infrastructure from the
    /// domain would be a cycle. A type the file uses without its name, a static class of extension methods, is named
    /// nowhere in it: then every destination counts, as before the types went apart.
    /// </summary>
    private static IEnumerable<Repair> ForGivenUp(string file, string project, string old, IReadOnlyList<TypeMove> moves, string root, string text)
    {
        var named = moves.Where(m => QualifiedNames.NamesIdentifier(text, m.To.Name)).ToList();
        var homes = named.Count > 0 ? named : moves;
        return [.. homes.Select(m => m.To.Namespace).Distinct().Select(ns => new ReplaceUsing(file, old, ns)),
            .. References(project, homes.Select(m => m.To.Project).Distinct(), root)];
    }

    /// <summary>
    /// The type's move in the file's own area first, else in the shared code; two homes are left as they are. Only a
    /// move out of a namespace the file uses counts: the file found the type there before, and a type of the team's
    /// that has a template's name is not the template's.
    /// </summary>
    private static IEnumerable<Repair> ForType(BuildError error, string name, string? area, TypeMap map, IReadOnlyList<string> usings, IReadOnlyList<string> declared, string root)
    {
        // The error is the evidence the file names the type. The file need not have a using of the old namespace:
        // C# resolves a name from the namespace the file declares and its parents, so a type of the old namespace
        // is visible with no using from the namespace itself or one nested in it - then the name alone decides the
        // using to add. A file that can reach the old namespace no other way may mean a type of its own: it is
        // left to a person.
        var moves = map.Moves.Where(m => m.To.Name == name && Reaches(area, m.To)
            && m.From.Namespace is { } from && (usings.Contains(from) || declared.Any(d => d == from || d.StartsWith(from + ".", StringComparison.Ordinal))))
            .Select(m => m.To).Distinct().ToList();
        var own = moves.Where(h => TypeMap.AreaOf(h.Project) == area).ToList();
        return (own.Count > 0 ? own : moves) is [var home]
            ? [new AddUsing(error.File, home.Namespace), .. References(error.Project, [home.Project], root)]
            : [];
    }

    /// <summary>A file of a service reaches its own service and the shared code; a file of the shared code, only that.</summary>
    private static bool Reaches(string? area, TypeHome home) => TypeMap.AreaOf(home.Project) is not { } other || other == area;

    private static IEnumerable<Repair> References(string project, IEnumerable<string> projects, string root) =>
        projects.Select(p => Path.GetFullPath(Path.Combine(root, p)))
            .Where(p => !SamePath(p, project))
            .Select(p => new AddReference(Path.GetFullPath(project), p));

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
