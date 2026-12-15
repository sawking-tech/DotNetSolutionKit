using System.Text.RegularExpressions;

namespace DotsKit.Solutions;

/// <summary>
/// The repair of a type the build cannot see although nothing moved (ADR-010, the inferred compensation): a project
/// that lost the transitive sight of a type names it by CS0246, CS0012 or a namespace by CS0234, and the index of the
/// solution's own sources answers where it lives. The repair is a reference of the project to the home, a using added
/// beside it, and it may be wrong: the name can live in two projects, or the reference would close a cycle - so it
/// runs under <c>Agree</c>, with the inference named, and every candidate that closes a cycle is dropped before the
/// question, not offered for a person to weed out.
/// </summary>
internal static partial class MissingReferenceRepairs
{
    private const string NamespaceCode = "CS0234";
    private const string TypeCode = "CS0246";
    private const string AssemblyCode = "CS0012";

    /// <summary>
    /// The repairs of every error the build wrote about a type nothing moved: the names grouped first, so one type
    /// named by a hundred errors of a project asks one question, not a hundred. A name the TypeMap followed went
    /// somewhere - that is <see cref="ReferenceRepairs"/>' case, not this one. A name with no home in the solution,
    /// a package's or a generated type, says nothing the index could answer. A namespace the build cannot see is
    /// answered by the project that declares it: the home is any type of it, one reference carries the whole namespace.
    /// </summary>
    /// <param name="errors">The build's errors, as <see cref="BuildErrors.Parse"/> gives them.</param>
    /// <param name="map">The types the template moved: a name here is another strategy's case.</param>
    /// <param name="index">The homes of the solution's own types.</param>
    /// <param name="graph">The parts each part references, as <see cref="PartReferences.Read"/> gives them.</param>
    /// <param name="root">The solution's root.</param>
    public static IReadOnlyList<Repair> Of(IReadOnlyList<BuildError> errors, TypeMap map, TypeIndex index,
        IReadOnlyDictionary<string, IReadOnlySet<string>> graph, string root)
    {
        var moved = map.Moves.Select(m => m.To.Name).ToHashSet(StringComparer.Ordinal);
        var typeRepairs = errors
            .Where(e => e.Code is TypeCode or AssemblyCode)
            .Select(e => (Error: e, Name: FirstQuoted(e.Message)))
            .Where(e => e.Name is { } && !moved.Contains(e.Name))
            .Select(e => (e.Error, e.Name, Homes: index.Find(e.Name!).Where(h => !string.Equals(h.Project, Relative(root, e.Error.Project), StringComparison.OrdinalIgnoreCase)).Distinct().ToList()))
            .Where(e => e.Homes.Count == 1)
            .GroupBy(e => e.Error.Project + '|' + e.Homes[0].Project, StringComparer.Ordinal)
            .SelectMany(g => g.Select(e => Repairs(e.Error, e.Error.File, e.Homes[0], graph, root)).SelectMany(r => r));
        // A namespace a build cannot see: the message names the missing piece and the namespace it was looked
        // in, so the namespace the home declares is the second one joined by the first: ST.Demo.Common + Contracts.
        var namespaceRepairs = errors
            .Where(e => e.Code == NamespaceCode)
            .Select(e => (Error: e, Namespace: MissingNamespace(e.Message)))
            .Where(e => e.Namespace is { })
            .Select(e => (e.Error, Homes: index.Namespace(e.Namespace!).Where(h => !string.Equals(h.Project, Relative(root, e.Error.Project), StringComparison.OrdinalIgnoreCase)).Distinct().ToList()))
            .Where(e => e.Homes.Count == 1)
            .GroupBy(e => e.Error.Project + '|' + e.Homes[0].Project, StringComparer.Ordinal)
            .SelectMany(g => g.Select(e => Repairs(e.Error, e.Error.File, e.Homes[0], graph, root)).SelectMany(r => r));
        return [.. typeRepairs.Concat(namespaceRepairs).Distinct()];
    }

    /// <summary>
    /// The one-line advice for what the build misses and the template dropped: a type deleted is said by its name -
    /// a compatibility copy beside the solution's own code or the template's replacement; a namespace the template
    /// gave up, which the solution's own types still declare, is named as the place the errors come from - move the
    /// types beside the solution's own domain code or keep the namespace declared. One line per name, whatever the
    /// count of errors. The advice is not a repair: the tool writes no line of a file the next version dropped.
    /// </summary>
    public static IReadOnlyList<string> Advise(IReadOnlyList<BuildError> errors, TypeMap map)
    {
        var deleted = errors
            .Where(e => e.Code is TypeCode or AssemblyCode)
            .Select(e => DeletedName(e.Message))
            .Where(n => n is { } && map.RemovedByName(n))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .Select(n => $"the template deleted {n}: no version after carries it - keep a compatibility copy beside the solution's own code, or take the template's replacement; the errors name the files that use it");
        var gaveUp = errors
            .Where(e => e.Code == NamespaceCode)
            .Select(e => MissingNamespace(e.Message))
            .Where(ns => ns is { } && map.GaveUp(ns))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .Select(ns => $"the template gave up namespace {ns}, and the solution's own types still declare it: move them beside the solution's own domain code, or keep the namespace declared - the errors from its files are this, named");
        return [.. deleted, .. gaveUp];
    }

    /// <summary>The name a missing-type error quotes, single quotes in English, double in others.</summary>
    [GeneratedRegex(@"['""](?<name>[\w.]+)['""]")]
    private static partial Regex Deleted();

    private static string? DeletedName(string message) =>
        Deleted().Match(message) is { Success: true } m ? m.Groups["name"].Value : null;

    /// <summary>The reference the project needs, and the using the file needs of the namespace the type lives in.</summary>
    private static IEnumerable<Repair> Repairs(BuildError error, string file, TypeHome home,
        IReadOnlyDictionary<string, IReadOnlySet<string>> graph, string root)
    {
        // The cycle check runs on parts, the units the upgrade orders: a reference the order of the upgrade could
        // not carry is a cycle, whatever the folders name the folders. Both sides go in one form, relative to the
        // root: the home the index names is relative already, the project of the error is made relative the same way.
        var consumer = Relative(root, error.Project);
        var homeRelative = RootedRelative(home.Project);
        if (ClosesACycle(consumer, homeRelative, graph))
        {
            return [];
        }

        return [new AddReference(Path.GetFullPath(error.Project), Path.GetFullPath(Path.Combine(root, homeRelative))),
            new AddUsing(file, home.Namespace)];
    }

    /// <summary>The home's path in the form the index and the graph hold: relative to the root with forward slashes,
    /// whatever separator the caller wrote it with.</summary>
    private static string RootedRelative(string homeProject) =>
        homeProject.Replace('\\', '/');

    /// <summary>Whether adding <paramref name="uses"/> to <paramref name="part"/> would close a cycle in the graph.</summary>
    private static bool ClosesACycle(string part, string uses, IReadOnlyDictionary<string, IReadOnlySet<string>> graph)
    {
        if (part == uses)
        {
            return true;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal) { uses };
        var queue = new Queue<string>();
        queue.Enqueue(uses);
        while (queue.Count > 0)
        {
            if (!graph.TryGetValue(queue.Dequeue(), out var referenced))
            {
                continue;
            }

            foreach (var next in referenced)
            {
                if (next == part)
                {
                    return true;
                }

                if (seen.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The names a message quotes, in order. Roslyn wraps a name in double quotes in some locales and in single ones in
    /// others - English writes <c>'IUnitOfWork'</c>, Russian writes <c>"IUnitOfWork"</c> - so both are read, and a name is
    /// never taken from the wrong pair. The words around the names differ by locale; the quoting is the constant.
    /// </summary>
    private static List<string> QuotedNames(string message)
    {
        var names = new List<string>();
        for (var at = 0; at < message.Length; at++)
        {
            var open = message[at];
            if (open is not ('\'' or '"'))
            {
                continue;
            }

            var close = message.IndexOf(open, at + 1);
            if (close < 0)
            {
                break;
            }

            names.Add(message[(at + 1)..close]);
            at = close;
        }

        return names;
    }

    /// <summary>The first name the message quotes: the type a code of a missing type speaks of.</summary>
    private static string? FirstQuoted(string message) => QuotedNames(message).FirstOrDefault();

    /// <summary>The namespace a CS0234 speaks of: the first quoted name is the piece it misses, the second is
    /// where it was looked in. The message is locale-independent here: both names are quoted, whatever the words
    /// between them, and the missing one joins under the looked-in one, as any MSBuild writes this pair.</summary>
    private static string? MissingNamespace(string message)
    {
        var quoted = QuotedNames(message);
        return quoted.Count < 2 ? null : quoted[1] + '.' + quoted[0];
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
