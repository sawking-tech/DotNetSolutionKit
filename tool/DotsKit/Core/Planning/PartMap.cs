namespace DotsKit.Core.Planning;

/// <summary>
/// A node of the plan's tree (ADR-010): a name, the paths of its own, and its children. A service's node holds its
/// projects as children, so the projects merge without a build between them and the node closes as one; a node with
/// no paths of its own is legal - it holds children only.
/// </summary>
internal sealed record PlanNode(string Name, IReadOnlyList<string> Paths, IReadOnlyList<PlanNode> Children)
{
    /// <summary>Whether the node ends with a check; the registry's word on the files it holds, wired by the gate step.</summary>
    public bool Gate { get; init; }
}

/// <summary>
/// The map of paths to the parts of an upgrade, derived from the structure of the tree (ADR-010): a project is a
/// folder that holds a .csproj, and a path belongs to the deepest project folder above it. What the folders are named
/// still follows the template's layout - a service under src/services, a project of src/common - but no part is cut
/// by a path prefix alone: a folder with no project in it is no part, and a project outside the template's folders is
/// a part of its own, named by the project.
/// </summary>
internal sealed class PartMap
{
    /// <summary>The folders that hold a project, deepest first, so the first prefix that matches is the nearest.</summary>
    private readonly IReadOnlyList<string> projects;

    private PartMap(IReadOnlyList<string> projects) => this.projects = projects;

    /// <summary>The map of the trees these paths are of: every folder holding a .csproj is a project.</summary>
    public static PartMap Of(IEnumerable<string> paths) =>
        new([.. paths.Where(p => p.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            .Select(FolderOf)
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(f => f.Length)]);

    /// <summary>The project folder the path sits in - the deepest one above it - or null when no project holds it. A project file is its own folder's.</summary>
    public string? ProjectFolderOf(string path) =>
        path.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase)
            ? FolderOf(path)
            : projects.FirstOrDefault(f => path.StartsWith(f + "/", StringComparison.Ordinal));

    private static string FolderOf(string path) =>
        path.LastIndexOf('/') is >= 0 and var slash ? path[..slash] : "";

    /// <summary>
    /// The part the structure places the path in, with no word of the registry: its service's, its project's, or the
    /// part of the folder the project sits in. Nothing here reads a folder's name: a project is a folder that holds a
    /// .csproj, and the part is that project, so a module the template adds - src/framework, a folder of the team's own -
    /// is a part the day it holds a project, with no line of this tool changed.
    /// </summary>
    public string? ModuleOf(string path)
    {
        // A solution file is no module, whatever its folder: the tool writes it by dotnet sln, its projects being what changes.
        if (Layout.IsSolutionName(path))
        {
            return null;
        }

        // A service's files go with the service: its projects are the node's children, merged and committed as one.
        if (Layout.ServiceFolderOf(path) is { } service)
        {
            return service[(service.LastIndexOf('/') + 1)..];
        }

        // A project is a part of its own, named by its folder from the root: src/common/ST.Demo.Common is
        // common/ST.Demo.Common, src/framework/X is framework/X.
        if (ProjectFolderOf(path) is { } project)
        {
            return PartNameOf(project);
        }

        // A path no project holds: its folder's part when the folder holds projects, else the shared part.
        for (var folder = Path.GetDirectoryName(path)?.Replace('\\', '/'); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder)?.Replace('\\', '/'))
        {
            if (projects.Any(p => p.StartsWith(folder + "/", StringComparison.Ordinal)))
            {
                return PartNameOf(folder);
            }
        }

        return null;
    }

    /// <summary>
    /// The name of a part a project folder belongs to: the folder from the root with the template's own first segment
    /// dropped ("src/common/X" is common/X, "src/framework" is framework), and a folder under src/services named by its
    /// service - the service is the node, its projects are that node's children. A folder that leaves no name - the
    /// template's own root, "src" - is no part: the path there belongs to the shared part.
    /// </summary>
    private static string? PartNameOf(string folder)
    {
        var segments = folder.Split('/');
        var name = segments switch
        {
            ["src", "services", var service, ..] => service,
            ["src", ..] => string.Join('/', segments[1..]),
            _ => folder,
        };

        return name.Length == 0 ? null : name;
    }

    /// <summary>
    /// The part a path belongs to, with the registry's word on what the structure does not place (ADR-010): such a
    /// path is the shared part when the registry names it - a wide-blast file such as Directory.Packages.props.
    /// A registry that named nothing has said nothing about this tree: cutting it is the caller's choice then, not
    /// this map's, and every path falls to the module it belongs to or to the shared part. A registry that named
    /// something and stayed silent on this path is a defect of the derivation: it stops the run rather than merging
    /// the file silently into the shared part.
    /// </summary>
    /// <param name="path">The path, relative to the root with forward slashes.</param>
    /// <param name="knownWide">Whether the registry answers for the path.</param>
    public string PartOf(string path, Func<string, bool> knownWide)
    {
        if (Layout.IsSolutionName(path))
        {
            return UpgradeParts.Shared;
        }

        return ModuleOf(path) ?? (knownWide(path) ? UpgradeParts.Shared
            : throw new InvalidOperationException($"{path} falls into no part of an upgrade: it is no project of the solution's modules, and the registry names other files but says nothing of this one, so the engine cannot say what its merge reaches. "
                + $"Add an entry for it to {Layout.ProtectedFilesLocalPath} or to the template's registry, then run again."));
    }

    /// <summary>The part of a path the registry has no word on: its module, or the shared part for what no module holds.</summary>
    public string PartOf(string path) =>
        Layout.IsSolutionName(path) ? UpgradeParts.Shared : ModuleOf(path) ?? UpgradeParts.Shared;

    /// <summary>
    /// The part a project takes part in the order with: the part of any project that is not a service's child - a
    /// service's projects merge with its node, and the order between services is an order of nodes, not of projects.
    /// Nothing here reads a folder's name: a module the template adds is ordered by the graph as common is.
    /// </summary>
    public string? OrderablePartOf(string projectPath) =>
        ModuleOf(projectPath) is { } part && Layout.ServiceFolderOf(projectPath) is null ? part : null;
}
