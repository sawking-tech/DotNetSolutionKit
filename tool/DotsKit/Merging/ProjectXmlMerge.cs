using System.Xml.Linq;

namespace DotsKit.Merging;

/// <summary>
/// The merge of a project file (<c>.csproj</c>): three texts of the same XML, where a line merge settles nothing when
/// the template permutes two blocks of <c>ProjectReference</c> and comments move with them. The result is the
/// solution's document with its references replaced by the merged set: a reference the template added joins, one it
/// removed leaves, one both kept but wrote differently takes the side that changed it. Every group's references are
/// sorted, so a permutation is no change at all. A <c>PackageReference</c> merges by the same rule, since 3.0 moves a
/// package's use to the capability or the framework that owns it. <c>AssemblyAttribute</c> merges the same way by its
/// <c>_Parameter1</c>: an <c>InternalsVisibleTo</c> the template added joins, or the solution's internals stay
/// invisible to the capability the template moved them for. Anything the XML cannot settle - a parse that fails, an
/// entry both sides changed differently - is a conflict, as a line merge would leave it.
/// </summary>
internal static class ProjectXmlMerge
{
    private static readonly XName ProjectReference = "ProjectReference";
    private static readonly XName PackageReference = "PackageReference";
    private static readonly XName AssemblyAttribute = "AssemblyAttribute";
    private static readonly XName Include = "Include";
    private static readonly XName Parameter = "_Parameter1";

    /// <summary>The merged text of a project, or null when the XML merge cannot settle it.</summary>
    /// <param name="solution">The solution's side.</param>
    /// <param name="base">The base both sides changed from.</param>
    /// <param name="template">The template's side.</param>
    /// <param name="conflicts">The entries both sides changed the way a person has to settle.</param>
    public static string? Of(string solution, string @base, string template, out int conflicts)
    {
        conflicts = 0;
        XDocument solutionDoc, baseDoc, templateDoc;
        try
        {
            solutionDoc = XDocument.Parse(solution);
            baseDoc = XDocument.Parse(@base);
            templateDoc = XDocument.Parse(template);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        // The merge knows the references and the assembly attributes; a change of the template anywhere else - a
        // property, an import, a target - is not its to settle: the line merge reads it, and its conflict stays.
        if (!DiffersOnlyInKnownKinds(baseDoc, templateDoc))
        {
            return null;
        }

        var merged = new XDocument(solutionDoc);
        MergeKind(merged, baseDoc, templateDoc, ProjectReference, IncludeOf, conflicts: ref conflicts);
        // A package the template moved to a capability or a framework leaves this project: its reference here goes, and
        // the reference on the target's side joins - the same rule as a project reference, and the version lives in the
        // central file, so the name is all this merge reads.
        MergeKind(merged, baseDoc, templateDoc, PackageReference, IncludeOf, conflicts: ref conflicts);
        MergeKind(merged, baseDoc, templateDoc, AssemblyAttribute, ParameterOf, conflicts: ref conflicts);
        if (conflicts > 0)
        {
            return null;
        }

        Sort(merged, ProjectReference, IncludeOf);
        Sort(merged, PackageReference, IncludeOf);
        return merged.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>
    /// Whether the template's document differs from the base only in the kinds this merge settles: with the
    /// references and the assembly attributes taken out, the two documents are the same tree.
    /// </summary>
    private static bool DiffersOnlyInKnownKinds(XDocument baseDoc, XDocument templateDoc) =>
        WithoutKnownKinds(baseDoc).Equals(WithoutKnownKinds(templateDoc));

    /// <summary>
    /// The document with every reference and assembly attribute removed, and the comments with them, as text without
    /// formatting. A comment travels with the block it explains - the template writes a TODO beside a reference it
    /// adds or keeps - so a comment left behind after its reference is gone would make the two documents differ where
    /// the merge settles everything.
    /// </summary>
    private static string WithoutKnownKinds(XDocument document)
    {
        var copy = new XDocument(document);
        copy.Descendants(ProjectReference).Remove();
        copy.Descendants(PackageReference).Remove();
        copy.Descendants(AssemblyAttribute).Remove();
        copy.DescendantNodes().OfType<XComment>().Remove();
        // A group that held nothing else is the kinds' own, and its blank element says nothing.
        copy.Descendants().Where(e => !e.HasElements && !e.HasAttributes && string.IsNullOrWhiteSpace(e.Value) && e.Name.Namespace == XNamespace.None && e.Name.LocalName == "ItemGroup").Remove();
        return copy.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>
    /// One kind of entry merged into the solution's document: added by the template joins, removed by it leaves
    /// unless the solution changed it meanwhile, kept by both but written differently takes the side that changed it.
    /// </summary>
    private static void MergeKind(XDocument merged, XDocument baseDoc, XDocument templateDoc, XName kind,
        Func<XElement, string> keyOf, ref int conflicts)
    {
        var solutionDoc = new XDocument(merged);
        var result = EntriesOf(solutionDoc, kind, keyOf);
        var baseEntries = EntriesOf(baseDoc, kind, keyOf);
        var templateEntries = EntriesOf(templateDoc, kind, keyOf);

        foreach (var (key, element) in templateEntries)
        {
            if (!baseEntries.ContainsKey(key) && !result.ContainsKey(key))
            {
                result[key] = new XElement(element);
            }
        }

        foreach (var (key, baseElement) in baseEntries)
        {
            if (templateEntries.ContainsKey(key) || !result.TryGetValue(key, out var own))
            {
                continue;
            }

            if (!XNode.DeepEquals(own, baseElement))
            {
                conflicts++;
                continue;
            }

            result.Remove(key);
        }

        foreach (var (key, baseElement) in baseEntries)
        {
            if (!templateEntries.TryGetValue(key, out var templateElement) || !result.TryGetValue(key, out var own))
            {
                continue;
            }

            var solutionChanged = !XNode.DeepEquals(own, baseElement);
            var templateChanged = !XNode.DeepEquals(templateElement, baseElement);
            if (solutionChanged && templateChanged && !XNode.DeepEquals(own, templateElement))
            {
                conflicts++;
                continue;
            }

            if (templateChanged && !solutionChanged)
            {
                result[key] = new XElement(templateElement);
            }
        }

        var anchor = merged.Descendants().FirstOrDefault(e => e.Elements(kind).Any());
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in merged.Descendants().Where(e => e.Elements(kind).Any()).ToList())
        {
            foreach (var element in group.Elements(kind).ToList())
            {
                var key = keyOf(element);
                if (!result.TryGetValue(key, out var updated))
                {
                    element.Remove();
                    continue;
                }

                present.Add(key);
                if (!XNode.DeepEquals(element, updated))
                {
                    element.ReplaceWith(new XElement(updated));
                }
            }
        }

        foreach (var (key, element) in result)
        {
            if (!present.Add(key))
            {
                continue;
            }

            if (anchor is null)
            {
                anchor = new XElement("ItemGroup");
                merged.Root?.Add(anchor);
            }

            anchor.Add(new XElement(element));
        }
    }

    /// <summary>Every group's entries of the kind in the order of their key, so a permutation of the source is no change.</summary>
    private static void Sort(XDocument document, XName kind, Func<XElement, string> keyOf)
    {
        foreach (var group in document.Descendants().Where(e => e.Elements(kind).Any()))
        {
            var ordered = group.Elements(kind).OrderBy(keyOf, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var element in group.Elements(kind).ToList())
            {
                element.Remove();
            }

            foreach (var element in ordered)
            {
                group.Add(element);
            }
        }
    }

    private static Dictionary<string, XElement> EntriesOf(XContainer document, XName kind, Func<XElement, string> keyOf) =>
        document.Descendants(kind)
            .GroupBy(keyOf, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    private static string IncludeOf(XElement element) => element.Attribute(Include)?.Value ?? "";

    private static string ParameterOf(XElement element) => element.Element(Parameter)?.Value ?? "";
}
