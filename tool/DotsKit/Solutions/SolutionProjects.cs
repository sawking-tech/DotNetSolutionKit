using System.Text.RegularExpressions;
using System.Xml.Linq;
using DotsKit.Io;

namespace DotsKit.Solutions;

/// <summary>
/// The projects of All.sln, through <c>dotnet sln</c>, never by editing its text: <c>dotnet sln add</c> gives a
/// project a new GUID each time, so two All.sln with the same projects differ as text. A service's projects go
/// into a solution folder named after the last segment of the service folder's name
/// (NamespaceRoot.ProductName.Sales.Orders -> Orders), Common's into Common - as the template's post-action does.
/// </summary>
internal interface ISolutionProjects
{
    Task<HashSet<string>> ListAsync(string solutionFile, CancellationToken ct);
    Task AddMissingAsync(string root, CancellationToken ct);
    Task RemoveMissingAsync(string root, CancellationToken ct);
    Task AddAsync(string solutionFile, IReadOnlyCollection<string> listedProjects, CancellationToken ct);
    Task RemoveAsync(string solutionFile, IReadOnlyCollection<string> listedProjects, CancellationToken ct);
}

internal sealed partial class SolutionProjects(IProcessRunner runner) : ISolutionProjects
{
    /// <summary>Matches a classic .sln project declaration while allowing commas inside the quoted display name.</summary>
    [GeneratedRegex("""^Project\("[^"]*"\)\s*=\s*"[^"]*"\s*,\s*"(?<path>[^"]+)"\s*,""")]
    private static partial Regex ClassicProjectLine();

    /// <summary>A service's projects sit one level down in its folder: src/services/&lt;service&gt;/&lt;project&gt;/*.csproj.</summary>
    private const int ProjectDepth = 1;

    private const string ProjectPattern = "*.csproj";

    /// <summary>
    /// <c>dotnet sln add</c> loads the project it adds through MSBuild, which imports the Directory.*.props and
    /// .targets above it; a merge that left one of them in conflict, as Directory.Build.props, has markers there that
    /// MSBuild cannot read. These MSBuild switches, read from the environment, leave them out. They are the second try
    /// only: the team's props may set the platforms of its projects, and an add that reads them maps the new project
    /// to those platforms in All.sln.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> WithoutDirectoryImports = new Dictionary<string, string>
    {
        ["ImportDirectoryBuildProps"] = "false",
        ["ImportDirectoryBuildTargets"] = "false",
        ["ImportDirectoryPackagesProps"] = "false",
    };

    /// <summary>
    /// A newer SDK adds a project's references along with it unless told not to: the second project of the same
    /// folder is then already there, which the SDK reports as a failure. Newer SDKs know the switch, older ones
    /// never add references; both come out of the attempts below, the imports left out only as the last resort.
    /// </summary>
    private static readonly (string[] Extra, IReadOnlyDictionary<string, string>? Environment)[] AddAttempts =
    [
        (["--include-references", "false"], null),
        ([], null),
        (["--include-references", "false"], WithoutDirectoryImports),
        ([], WithoutDirectoryImports),
    ];

    /// <summary>
    /// The projects a generated tree has, as All.sln lists them, relative to it: the template's All.sln lists every
    /// project under src, so the files say it without a <c>dotnet sln list</c>.
    /// </summary>
    public static HashSet<string> InTree(string root)
    {
        var src = Path.Combine(root, Layout.SourceFolder);
        if (!Directory.Exists(src))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        return Folders.FilesOf(src)
            .Where(p => p.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetRelativePath(Layout.ServicesOf(root), p).Replace('\\', '/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static string FolderOf(string serviceFolderName) => serviceFolderName[(serviceFolderName.LastIndexOf('.') + 1)..];

    /// <summary>The solution folder a project listed relative to All.sln belongs in.</summary>
    public static string FolderOfListed(string project)
    {
        var first = project.Split('/')[0];
        return first == ".." ? Layout.CommonSolutionFolder : FolderOf(first);
    }

    public async Task<HashSet<string>> ListAsync(string solutionFile, CancellationToken ct)
    {
        // Before anything reads or rewrites the file: dotnet sln rewrites All.sln on add and remove, and it drops
        // a Project line that misses its EndProject without a word - the solution loses a project of the team's.
        if (WhyMalformed(await File.ReadAllTextAsync(solutionFile, ct)) is { } why)
        {
            throw new InvalidOperationException($"{solutionFile} {why}: fix the pairing, then run again.");
        }

        var listed = await runner.RunCheckedAsync("dotnet", ["sln", solutionFile, "list"], DirectoryOf(solutionFile), ct);
        return listed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            .Select(l => l.Replace('\\', '/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why the text of a solution file is not safe to hand to dotnet sln; null when it is. Each Project line is
    /// closed by its EndProject before the next: dotnet sln silently drops an unclosed one when it rewrites the file.
    /// </summary>
    public static string? WhyMalformed(string text)
    {
        var open = 0;
        var openedAt = 0;
        var line = 0;
        foreach (var raw in text.Split('\n'))
        {
            line++;
            var trimmed = raw.TrimEnd();
            if (trimmed.StartsWith("Project(", StringComparison.Ordinal))
            {
                if (open > 0)
                {
                    return $"is malformed: the Project of line {openedAt} has no EndProject before the Project of line {line}";
                }

                (open, openedAt) = (1, line);
            }
            else if (trimmed == "EndProject")
            {
                if (open == 0)
                {
                    return $"is malformed: the EndProject of line {line} closes no Project";
                }

                open = 0;
            }
        }

        return open > 0 ? $"is malformed: the Project of line {openedAt} has no EndProject" : null;
    }

    /// <summary>Adds every service project of the solution All.sln does not list yet.</summary>
    public async Task AddMissingAsync(string root, CancellationToken ct)
    {
        var solutionFile = Layout.SolutionFileOf(root);
        var listed = await ListedFastAsync(solutionFile, ct);
        await AddAsync(solutionFile, [.. ServiceProjects(root).Select(p => Relative(solutionFile, p)).Where(p => !listed.Contains(p))], ct);
    }

    /// <summary>Removes from All.sln every project whose file is gone, as when a service folder is generated again.</summary>
    public async Task RemoveMissingAsync(string root, CancellationToken ct)
    {
        var solutionFile = Layout.SolutionFileOf(root);
        var gone = (await ListedFastAsync(solutionFile, ct)).Where(p => !File.Exists(Path.Combine(DirectoryOf(solutionFile), p))).ToList();
        await RemoveAsync(solutionFile, gone, ct);
    }

    /// <summary>Reads classic .sln files in-process after malformation check; falls back to dotnet sln list for .slnx.</summary>
    private async Task<HashSet<string>> ListedFastAsync(string solutionFile, CancellationToken ct)
    {
        if (!solutionFile.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
        {
            return await ListAsync(solutionFile, ct);
        }

        var text = await File.ReadAllTextAsync(solutionFile, ct);
        if (WhyMalformed(text) is { } why)
        {
            throw new InvalidOperationException($"{solutionFile} {why}: fix the pairing, then run again.");
        }

        return ReadListed(text);
    }

    /// <summary>
    /// One <c>dotnet sln add</c> per solution folder, each a process of half a second or more; a folder with more
    /// projects than one command line holds takes a batch at a time (<see cref="CommandLine"/>).
    /// </summary>
    public async Task AddAsync(string solutionFile, IReadOnlyCollection<string> listedProjects, CancellationToken ct)
    {
        foreach (var folder in listedProjects.GroupBy(FolderOfListed, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            string[] command = ["sln", solutionFile, "add"], options = ["--solution-folder", folder.Key];
            foreach (var batch in CommandLine.Batches(folder.Order(StringComparer.Ordinal), [.. command, .. options]))
            {
                await AddBatchAsync(solutionFile, command, batch, options, ct);
            }
        }
    }

    /// <summary>One <c>dotnet sln remove</c> for as many as one command line holds; none when there is nothing to remove.</summary>
    public async Task RemoveAsync(string solutionFile, IReadOnlyCollection<string> listedProjects, CancellationToken ct)
    {
        string[] command = ["sln", solutionFile, "remove"];
        foreach (var batch in CommandLine.Batches(listedProjects.Order(StringComparer.Ordinal), command))
        {
            await runner.RunCheckedAsync("dotnet", [.. command, .. batch], DirectoryOf(solutionFile), ct);
        }
    }

    /// <summary>One batch of <c>dotnet sln add</c>; the attempts cover the SDK versions and a props file in conflict.</summary>
    private async Task AddBatchAsync(string solutionFile, string[] command, IReadOnlyList<string> batch, string[] options, CancellationToken ct)
    {
        string[] args = [.. command, .. batch, .. options];
        InvalidOperationException? failure = null;
        foreach (var (extra, environment) in AddAttempts)
        {
            try
            {
                await runner.RunCheckedAsync("dotnet", [.. args, .. extra], DirectoryOf(solutionFile), ct, environment);
                return;
            }
            catch (InvalidOperationException ex)
            {
                failure = ex;
            }
        }

        // What the SDK calls a failure may be a project it has just added as a reference of another in the batch.
        var listed = await ListAsync(solutionFile, ct);
        if (batch.All(listed.Contains))
        {
            return;
        }

        throw failure!;
    }

    private static IEnumerable<string> ServiceProjects(string root) =>
        Directory.GetDirectories(Layout.ServicesOf(root))
            .SelectMany(service => Directory.GetFiles(service, ProjectPattern,
                new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = ProjectDepth }))
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// The membership of every solution file in <paramref name="solutionFiles"/>, in the form the file itself lists
    /// projects: the three texts - the tree's, the base output's and the target's - are read the same way, so a project
    /// the template added is seen once, and a project of the team's own stays out. A path either output lacks makes no
    /// entry, and the file's own list decides nothing there: it keeps what it has. A project is listed from the
    /// target's own text, not the solution's tree: a solution generated anew has the target as the tree it becomes.
    /// </summary>
    public static MembershipChange MembershipOf(string root, string baseDir, string nextDir, IReadOnlyList<string> solutionFiles) =>
        new([.. solutionFiles.Select(file => new SolutionMembership(file,
            ProjectChange.Of(
                Listed(root, file),
                ListedGenerated(baseDir, file),
                ListedGenerated(nextDir, file))))]);

    /// <summary>
    /// For a generated template tree's main <c>All.sln</c>, reads project paths directly from <c>src/</c> via
    /// <see cref="InTree"/> when projects exist on disk, avoiding redundant <c>dotnet sln add</c> calls during staging.
    /// Falls back to <see cref="Listed"/> when a synthetic test supplies <c>All.sln</c> text without <c>.csproj</c> files.
    /// </summary>
    private static HashSet<string> ListedGenerated(string tree, string solutionFile)
    {
        if (Layout.IsMainSolutionFile(solutionFile))
        {
            var inTree = InTree(tree);
            if (inTree.Count > 0)
            {
                return inTree;
            }
        }

        return Listed(tree, solutionFile);
    }

    /// <summary>The projects a solution file of the tree lists; a file a tree does not have lists nothing.</summary>
    private static HashSet<string> Listed(string tree, string solutionFile)
    {
        var path = Path.Combine(tree, solutionFile);
        return File.Exists(path)
            ? ReadListed(File.ReadAllText(path))
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The projects a solution's text lists, in the form its lines write them: relative to the file's own folder, with
    /// forward slashes. The three-way merge reads three texts, so no <c>dotnet sln</c> process runs for an output the
    /// tool only reads - the same solution file in a template output lists its projects the same way.
    /// </summary>
    internal static HashSet<string> ReadListed(string text)
    {
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var trimmedStart = text.TrimStart();
        if (trimmedStart.StartsWith('<'))
        {
            try
            {
                var doc = XDocument.Parse(text);
                foreach (var project in doc.Descendants("Project"))
                {
                    if (project.Attribute("Path")?.Value.Replace('\\', '/') is { } path
                        && path.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        listed.Add(path);
                    }
                }
            }
            catch (System.Xml.XmlException)
            {
            }

            return listed;
        }

        foreach (var raw in text.Split('\n'))
        {
            var match = ClassicProjectLine().Match(raw.TrimEnd('\r').Trim());
            if (!match.Success)
            {
                continue;
            }

            var path = match.Groups["path"].Value.Trim().Replace('\\', '/');
            if (path.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            {
                listed.Add(path);
            }
        }

        return listed;
    }

    private static string DirectoryOf(string solutionFile) => Path.GetDirectoryName(solutionFile)!;

    private static string Relative(string solutionFile, string project) =>
        Path.GetRelativePath(DirectoryOf(solutionFile), project).Replace('\\', '/');
}
