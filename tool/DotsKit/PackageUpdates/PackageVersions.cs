using System.Text.RegularExpressions;
using DotsKit.Io;
using DotsKit.Merging;

namespace DotsKit.PackageUpdates;

/// <summary>
/// The package versions of a generated tree, in the files of central package management: src/Directory.Packages.props
/// and the files of src/package-versions it imports. Each version is a line <c>&lt;PackageVersion Include="X" Version="Y" /&gt;</c>,
/// or <c>Update="X"</c> where a flag's file moves the version of a package another file declares.
/// </summary>
internal static partial class PackageVersions
{
    private const string Central = "src/Directory.Packages.props";
    private const string PerFlag = "src/package-versions/";
    private const string ItemGroupEnd = "</ItemGroup>";

    [GeneratedRegex("""(?<head><PackageVersion\s+(?<kind>Include|Update)="(?<name>[^"]+)"\s+Version=")(?<version>[^"]+)(?<tail>")""")]
    private static partial Regex Line();

    public static bool IsVersionsFile(string path) =>
        path == Central || path == RootCentral || (path.StartsWith(PerFlag, StringComparison.Ordinal) && path.EndsWith(".props", StringComparison.Ordinal));

    /// <summary>
    /// The version files of a tree in the order MSBuild reads them: the central file, then the files it imports by the
    /// mask <c>package-versions/*.props</c>, which MSBuild takes in the order of the paths. A later file's
    /// <c>Update</c> overrides an earlier <c>Include</c>, and that is the reading the policy and the report must
    /// reproduce, byte for byte the same on every file system - the plain enumeration of a folder is not ordered alike.
    /// </summary>
    private static IEnumerable<string> VersionFilesIn(string root) =>
        Folders.RelativeFiles(root).Where(IsVersionsFile).OrderBy(OrderOf).ThenBy(p => p, StringComparer.Ordinal);

    /// <summary>The central file first - MSBuild imports the others from it - then the rest by path, as MSBuild does.</summary>
    private static int OrderOf(string path) => path is Central or RootCentral ? 0 : 1;

    /// <summary>
    /// Central package management at the root of a solution, where MSBuild also looks and where the template kept it
    /// before 2.0: a solution of 1.x declares its versions there, and they are the team's to keep.
    /// </summary>
    private const string RootCentral = "Directory.Packages.props";

    /// <summary>Every package of a text with its version; a later declaration wins, matching MSBuild evaluation.</summary>
    public static Dictionary<string, string> Read(string text)
    {
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Line().Matches(text))
        {
            versions[match.Groups["name"].Value] = match.Groups["version"].Value;
        }

        return versions;
    }

    /// <summary>The text with each package's version as <paramref name="versionOf"/> gives it.</summary>
    public static string Rewrite(string text, Func<string, string, string> versionOf) =>
        Rewrite(text, (name, version, _) => versionOf(name, version));

    private static string Rewrite(string text, Func<string, string, bool, string> versionOf) =>
        Line().Replace(text, m =>
            m.Groups["head"].Value
            + versionOf(
                m.Groups["name"].Value,
                m.Groups["version"].Value,
                m.Groups["kind"].Value.Equals("Update", StringComparison.OrdinalIgnoreCase))
            + m.Groups["tail"].Value);

    /// <summary>
    /// Puts the policy of the solution into what the template gives now, before the merge: a pinned version, and a
    /// version the policy holds back, are written in the template's files, so these lines never conflict with the
    /// solution's. Returns what the report says about each package that changes or is held.
    /// </summary>
    /// <param name="baseDir">What the template gave before; null for a new solution.</param>
    /// <param name="nextDir">What the template gives now; its version files are rewritten in place.</param>
    /// <param name="policy">The solution's policy: the pinned versions and how far an update goes.</param>
    /// <param name="majorUpgrade">The template moves to its next major version: a package's major version may come with it.</param>
    /// <param name="held">
    /// The paths <c>.dotskitignore</c> holds: no version file of them is written, so a path the team keeps out of an
    /// upgrade stays as the team has it.
    /// </param>
    public static IReadOnlyList<string> Hold(string? baseDir, string nextDir, PackagePolicy policy, bool majorUpgrade, IReadOnlySet<string>? held = null)
    {
        var had = baseDir is null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : All(baseDir);
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        var brought = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in VersionFilesIn(nextDir).Where(p => held is null || !held.Contains(p)))
        {
            // Through FileText, so the byte order mark the template gives stays.
            var file = FileText.Read(nextDir, path)!;
            // A flag added now brings the versions its dependencies need: they are new to the solution, not an update of its old package.
            var newFlagFile = baseDir is not null && path.StartsWith(PerFlag, StringComparison.Ordinal) && !File.Exists(Path.Combine(baseDir, path));
            var rewritten = Rewrite(file.Text, (name, version, isUpdate) =>
            {
                brought.Add(name);
                // An Update in a new flag file introduces a version the flag requires, whereas an Include moved
                // from central props into a new flag file still tracks a package the solution already had.
                var current = newFlagFile && isUpdate ? null : had.GetValueOrDefault(name);
                var decision = policy.Decide(name, current, version, majorUpgrade);
                if (decision.Line is not null)
                {
                    lines.Add($"{name}: {decision.Line}");
                }

                return decision.Version;
            });
            if (rewritten != file.Text)
            {
                File.WriteAllBytes(Path.Combine(nextDir, path), (file with { Text = rewritten }).ToBytes());
            }
        }
        // A pin of a package the template does not have - or of a misspelt one - pins nothing, and says so.
        foreach (var (name, version) in policy.Pinned.Where(p => !brought.Contains(p.Key)))
        {
            lines.Add($"{name}: pinned on {version}, not among the template's packages");
        }

        return [.. lines];
    }

    /// <summary>
    /// A step of an upgrade a part at a time: a package the template no longer declares keeps its version from
    /// <paramref name="before"/> while a project of the tree still references it - the project of a part not merged
    /// yet - so the shared part does not break the parts after it; the part that drops the last reference drops it.
    /// The two trees of a step are kept alike, so the next step's base is this step's next tree.
    /// </summary>
    /// <param name="tree">A tree of the template's output; its Directory.Packages.props is written in place.</param>
    /// <param name="before">The template's whole output before the upgrade, where a kept version is read.</param>
    /// <param name="solution">
    /// The solution's root: a project of the team's - one the template's output does not have - that references a
    /// package the template drops keeps the package's version too, as the merge would otherwise take the line the
    /// team never touched out of the central file; a package of the team's own, which no output of the template
    /// declares, keeps its line the same way.
    /// </param>
    /// <param name="held">
    /// The paths <c>.dotskitignore</c> holds: the central file of them takes no line, since the upgrade writes no line
    /// of a held file.
    /// </param>
    public static void KeepReferenced(string tree, string before, string solution, IReadOnlySet<string>? held = null)
    {
        var central = FileText.Read(tree, Central);
        if (central is null || held?.Contains(Central) == true)
        {
            return;
        }

        var declared = All(tree);
        var had = All(before);
        // The solution's own packages: a team's PackageVersion line sits in a block the template rewrites, and a
        // merge resolved to the template's side would take it along (NU1010). The template's own last version wins.
        foreach (var (name, version) in All(solution))
        {
            had.TryAdd(name, version);
        }

        var kept = ReferencedIn(tree).Concat(ReferencedInTeamProjects(tree, solution))
            .Where(name => !declared.ContainsKey(name) && had.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var end = central.Text.LastIndexOf(ItemGroupEnd, StringComparison.Ordinal);
        if (kept.Count == 0 || end < 0)
        {
            return;
        }

        var newLine = central.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = string.Concat(kept.Select(name => $"    <PackageVersion Include=\"{name}\" Version=\"{had[name]}\" />{newLine}"));
        var lineStart = central.Text.LastIndexOf('\n', end) + 1;
        File.WriteAllBytes(Path.Combine(tree, Central), (central with { Text = central.Text.Insert(lineStart, lines) }).ToBytes());
    }

    [GeneratedRegex("""<PackageReference\b[^>]*?\sInclude="(?<name>[^"]+)""")]
    private static partial Regex Reference();

    /// <summary>The packages the projects and props of a tree reference.</summary>
    private static IEnumerable<string> ReferencedIn(string root) =>
        Folders.RelativeFiles(root)
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".props", StringComparison.OrdinalIgnoreCase))
            .SelectMany(p => References(root, p));

    /// <summary>
    /// The packages the projects of the team reference: one the template's output does not have. A project of the
    /// template's that an older release had is replaced by the merge, so its reference goes with it; keeping the
    /// package for it would put a line at the end of the central file that a team's line there collides with.
    /// </summary>
    private static IEnumerable<string> ReferencedInTeamProjects(string tree, string solution) =>
        Folders.RelativeFiles(solution)
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(tree, p)))
            .SelectMany(p => References(solution, p));

    private static IEnumerable<string> References(string root, string path) =>
        Reference().Matches(FileText.Read(root, path)?.Text ?? "").Select(m => m.Groups["name"].Value);

    /// <summary>Every package the version files of a tree declare, the central file and each flag's, with its version.</summary>
    public static Dictionary<string, string> All(string root)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in VersionFilesIn(root))
        {
            foreach (var (name, version) in Read(FileText.Read(root, path)!.Text))
            {
                all[name] = version;
            }
        }

        return all;
    }
}
