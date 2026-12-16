using DotsKit.Io;

namespace DotsKit.Merging;

/// <summary>Merges the template's output into a solution by git, leaving the merge for a person to commit.</summary>
internal interface IGitMerge
{
    /// <summary>
    /// Brings the <paramref name="next"/> output into the working branch over the <paramref name="base"/> one, and
    /// returns the files left in conflict.
    /// </summary>
    /// <param name="root">The solution's root.</param>
    /// <param name="base">The template's output the solution came from.</param>
    /// <param name="next">The template's output the solution goes to.</param>
    /// <param name="preferTemplate">--force: a conflict takes the template's side, apart from a file the registry keeps out of it.</param>
    /// <param name="markBase">--conflict-style zdiff3: a conflict is marked with its base, as zdiff3 writes it; plain is the default.</param>
    /// <param name="ct">Cancels the merge.</param>
    /// <param name="protectedFromForce">
    /// The files whose registry entry forbids <c>--force</c> (ADR-010), relative to the root: they keep their conflict
    /// however the flag was passed. Null for a command that has no registry to read, as <c>dotskit new</c>.
    /// </param>
    /// <param name="writtenByTheTool">
    /// The files the registry makes the tool's to write (ADR-010), relative to the root: a structural-aggregator states
    /// a build graph, which <c>dotnet sln</c> writes from the projects it lists, so the merge never carries it into the
    /// template's tree. Null for a command that has no registry to read, as <c>dotskit new</c>.
    /// </param>
    /// <param name="atomic">The files of the atomic class (ADR-010): never line-merged - taken whole by one side
    /// or standing as one conflict, whatever the flags say. Null reads none.</param>
    Task<IReadOnlyList<string>> MergeAsync(string root, TemplateCommit @base, TemplateCommit next, bool preferTemplate, bool markBase, CancellationToken ct,
        IReadOnlySet<string>? protectedFromForce = null, IReadOnlySet<string>? writtenByTheTool = null, IReadOnlySet<string>? atomic = null);
    /// <summary>Adds the files the tool wrote beside the merge to it, so <c>git merge --abort</c> puts them back too.</summary>
    Task StageAsync(string root, IReadOnlyList<string> paths, CancellationToken ct, bool force = false);

    /// <summary>Undoes a merge this run started: a later step of the command failed.</summary>
    Task AbortAsync(string root, CancellationToken ct);

    /// <summary>
    /// The files of the next output the merge left off the branch: those the solution's git ignores, and All.sln. A
    /// new one of them, as the secrets file of a new service, the writer adds beside the merge.
    /// </summary>
    IReadOnlySet<string> LeftOut { get; }

    /// <summary>
    /// --force: the files whose team's lines gave way to the template's - a delete/modify resolved for the template's
    /// side, or a conflict the merge took the template's lines in. Named for the plan, never written.
    /// </summary>
    IReadOnlyList<string> Taken { get; }
}

internal static class GitMergeExtensions
{
    /// <summary>
    /// Undoes the merge after <paramref name="cause"/>; when the undo fails too, the error says both, the cause
    /// first, so the reader learns what failed before what is left to put back.
    /// </summary>
    public static async Task AbortKeepingTheCauseAsync(this IGitMerge git, string root, Exception cause)
    {
        try
        {
            await git.AbortAsync(root, CancellationToken.None);
        }
        catch (InvalidOperationException undo)
        {
            throw new InvalidOperationException($"{cause.Message} {undo.Message}", cause);
        }
    }
}

/// <summary>A tree the template generated and the version it is of.</summary>
internal sealed record TemplateCommit(string Tree, string Version);

/// <summary>
/// The branch dotskit/template holds what the template gave the solution, a commit per output. Every run goes the
/// same way: git knows the base when the branch's tip has the base's tree and the working branch has the tip in its
/// history; otherwise the base is committed - the branch's first commit has no parent - and adopted the way
/// <c>git merge -s ours</c> would, by plumbing, which keeps the solution's files and tells git the base. Then the
/// next output is committed on top and merged with <c>--no-commit</c>: git keeps the team's changes, follows the files the template moved, marks a
/// conflict for the IDE, and <c>git merge --abort</c> undoes it.
/// The commits are made with git's plumbing and an index of their own: nothing is checked out, no commit hook runs. What
/// the solution's git ignores, a local secret among them, and All.sln, which changes by <c>dotnet sln</c>, are never
/// in the branch.
/// A file both sides changed is merged by <see cref="StyleMergeDriver"/>, given to this one merge by <c>-c</c> and an
/// attributes file of its own: the solution's config and files are not touched. The solution's .gitattributes wins
/// over that file, so a file with a merge of its own, as one of Git LFS, keeps it. A conflict is marked plain,
/// &lt;&lt;&lt;&lt;&lt;&lt;&lt; solution / ======= / &gt;&gt;&gt;&gt;&gt;&gt;&gt; template; --conflict-style zdiff3 marks it with
/// its base too, as zdiff3 writes it: the driver runs <c>git merge-file --zdiff3</c> and the merge carries
/// <c>merge.conflictstyle=zdiff3</c> for a file git merges without the driver. A file both sides added gets the
/// solution's side as its base in the index, so an IDE opens it with its merge view instead of raw text.
/// Every git command this class and <see cref="GitClient"/> run is listed in docs/getting-started/tool.md, "What
/// dotskit runs in git", by what it does to the repository: a command added or changed here goes there too.
/// </summary>
/// <param name="runner">Runs git.</param>
/// <param name="self">The command line that runs dotskit again (<see cref="SelfCommand"/>), for git to run the driver.</param>
internal sealed partial class GitTemplateMerge(IProcessRunner runner, string self) : IGitMerge
{
    public const string Branch = "dotskit/template";

    private const string BranchRef = "refs/heads/" + Branch;
    private const string IndexVariable = "GIT_INDEX_FILE";
    private const string Driver = "dotskit";
    private const string GlobalAttributes = "git/attributes";
    private const string IndexLock = "index.lock";

    /// <summary>The files of the plan the tool writes itself (ADR-010): never in the template's tree, never merged.</summary>
    private IReadOnlySet<string> _writtenByTheTool = new HashSet<string>();

    /// <summary>--force: a line both sides changed takes the template's.</summary>
    private static readonly string[] TheirsOption = ["-X", "theirs"];

    /// <summary>--conflict-style zdiff3: a conflict a driver or git marks itself carries its base, as zdiff3 writes it.</summary>
    private const string ConflictStyle = "merge.conflictstyle=zdiff3";

    /// <summary>--force: the merge driver, a process git starts, names here each file whose conflict took the template's lines.</summary>
    public const string TakenReportVariable = "DOTSKIT_TAKEN_REPORT";

    private readonly GitClient _git = new(runner);

    /// <summary>The working branch's commit and the branch's tip before this run, put back by <see cref="AbortAsync"/>.</summary>
    private Before? _before;

    public IReadOnlySet<string> LeftOut { get; private set; } = new HashSet<string>();

    public IReadOnlyList<string> Taken { get; private set; } = [];

    public async Task<IReadOnlyList<string>> MergeAsync(string root, TemplateCommit @base, TemplateCommit next, bool preferTemplate, bool markBase, CancellationToken ct,
        IReadOnlySet<string>? protectedFromForce = null, IReadOnlySet<string>? writtenByTheTool = null, IReadOnlySet<string>? atomic = null)
    {
        // The registry's word on the file being the tool's to write (ADR-010): a structural-aggregator states a build
        // graph, which dotnet sln writes from the projects it lists - no merge of its GUID lines can keep two apart.
        _writtenByTheTool = writtenByTheTool ?? new HashSet<string>();
        await RefuseAMergeInProgressAsync(root, ct);
        await RefuseAChangedTreeAsync(root, ct);
        _before = new((await runner.RunCheckedAsync("git", ["rev-parse", "HEAD"], root, ct)).Trim(), await TipAsync(root, ct));
        LeftOut = new HashSet<string>();
        Taken = [];
        try
        {
            return await MergeOverAsync(root, _before.Head, _before.Tip, @base, next, preferTemplate, markBase, protectedFromForce ?? new HashSet<string>(), atomic ?? new HashSet<string>(), ct);
        }
        catch (Exception failure)
        {
            await this.AbortKeepingTheCauseAsync(root, failure);
            throw;
        }
    }

    /// <summary>
    /// The merge of the two outputs into the solution. <paramref name="protectedFromForce"/> names the files whose
    /// registry entry forbids <c>--force</c> (ADR-010): they keep their conflict whatever the flag, since taking a file
    /// whose merge reaches the whole solution whole settles nothing.
    /// </summary>
    private async Task<IReadOnlyList<string>> MergeOverAsync(string root, string head, string? tip, TemplateCommit @base, TemplateCommit next, bool preferTemplate,
        bool markBase, IReadOnlySet<string> protectedFromForce, IReadOnlySet<string> atomic, CancellationToken ct)
    {
        var baseCommit = await KnownBaseAsync(root, head, tip, @base, ct);
        var nextCommit = await CommitAsync(root, next.Tree, baseCommit, $"dotskit: the template {next.Version}", ct);
        // Moved only from the tip read above: a commit another run put there in between is not lost (empty: no branch yet).
        await runner.RunCheckedAsync("git", ["update-ref", BranchRef, nextCommit, tip ?? ""], root, ct);
        // --force: the driver, a process git starts, names the files whose conflicts took the template's lines through a report.
        var takenReport = preferTemplate ? Path.Combine(Folders.NewTemp("taken-report"), "taken.txt") : null;
        // git merge asks for the committer before it merges, though the commit it would make is deferred: the
        // identity the team's git has, the tool's own where there is none.
        var identity = await Git.IdentityArgsAsync(runner, root, ct);
        var merge = await runner.RunAsync("git",
            [.. identity, .. await DriverConfigAsync(root, preferTemplate, markBase, protectedFromForce, atomic, ct), "merge", "--no-ff", "--no-commit",
                .. preferTemplate ? TheirsOption : [], Branch], root, ct,
            environment: takenReport is null ? null : new Dictionary<string, string> { [TakenReportVariable] = takenReport });
        var conflicts = await PathsAsync(root, ["diff", "--name-only", "-z", "--diff-filter=U"], null, ct);
        if (merge.Code != 0 && conflicts.Count == 0)
        {
            throw new InvalidOperationException($"git could not merge {Branch}: {FirstLine(merge)} Nothing is merged: the commit and the branch of this run are put back.");
        }

        var takenFromReport = takenReport is not null && File.Exists(takenReport)
            ? File.ReadAllLines(takenReport).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal)
            : [];

        await GiveBothAddedABaseAsync(root, ct);

        // A conflict with no stage 2 is a file the solution's side removed: git ls-files -u lists the stages of each.
        var stages = (await PathsAsync(root, ["ls-files", "-u", "-z"], null, ct))
            .Select(e => e.Split('\t', 2)).Where(e => e.Length == 2)
            .Select(e => (Stage: e[0].Split(' ', 3)[2], Path: e[1]))
            .GroupBy(e => e.Path, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Stage).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var ours = stages.Where(s => s.Value.Contains("2")).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        // Only a file with both sides has the template's version to take: one the template removed has none.
        var theirs = stages.Where(s => s.Value.Contains("3")).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var restyled = conflicts.Where(p => !ours.Contains(p) && OnlyRestyled(p, @base.Tree, next.Tree)).ToList();
        // --force: a delete/modify conflict follows the template too; -X theirs does not touch it. A file the registry
        // keeps out of --force's reach keeps its conflict here as well: no side is taken for a file whose merge reaches
        // the whole solution. -X theirs reaches no protected file either, since the driver above runs in its place.
        IReadOnlyList<string> forced = preferTemplate ? [.. conflicts.Except(restyled, StringComparer.Ordinal).Except(protectedFromForce, StringComparer.Ordinal)] : [];
        var resolvedByForce = forced.Count > 0 ? await ResolveDeletedAsync(root, forced, ct) : [];
        await _git.RemoveAsync(root, restyled, ct);
        // A conflict the repair alone made on the solution's side - the file differs from its base only by added
        // using lines - takes the template's version: the build after the merge names what the file still misses,
        // and a using the team added by hand comes back with the same name. A protected file is no such file: its
        // conflict stays for a person, as --force and the repair both stop at it.
        var repairAlone = new List<string>();
        foreach (var path in conflicts.Except(restyled).Except(resolvedByForce, StringComparer.Ordinal)
            .Where(p => ours.Contains(p) && theirs.Contains(p) && !protectedFromForce.Contains(p)))
        {
            if (await OnlyAddedUsingsAsync(root, path, ct))
            {
                repairAlone.Add(path);
            }
        }

        if (repairAlone.Count > 0)
        {
            await runner.RunCheckedAsync("git", ["checkout", "--theirs", "--", .. repairAlone], root, ct);
            // Stage resolved files so they do not remain unmerged (UU) in the git index.
            await runner.RunCheckedAsync("git", ["add", "--", .. repairAlone], root, ct);
        }

        Taken = [.. takenFromReport.Concat(resolvedByForce).Distinct().OrderBy(p => p, StringComparer.Ordinal)];
        return [.. conflicts.Except(restyled, StringComparer.Ordinal).Except(resolvedByForce).Except(repairAlone, StringComparer.Ordinal)];
    }

    /// <summary>
    /// --force: a file one side of the merge removed, resolved for the template's side. Where the template removed it,
    /// the file goes; where the solution removed it, the template's version comes. Named in <see cref="Taken"/>.
    /// </summary>
    private async Task<IReadOnlyList<string>> ResolveDeletedAsync(string root, IReadOnlyList<string> conflicts, CancellationToken ct)
    {
        var stages = (await PathsAsync(root, ["ls-files", "-u", "-z"], null, ct))
            .Select(e => e.Split('\t', 2)).Where(e => e.Length == 2)
            .Select(e => (Stage: e[0].Split(' ', 3)[2], Path: e[1]))
            .GroupBy(e => e.Path, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Stage).ToHashSet(), StringComparer.Ordinal);
        List<string> resolved = [];
        foreach (var path in conflicts)
        {
            if (!stages.TryGetValue(path, out var have))
            {
                continue;
            }
            if (!have.Contains("2") && have.Contains("3"))
            {
                await runner.RunCheckedAsync("git", ["checkout", "--theirs", "--", path], root, ct);
                await runner.RunCheckedAsync("git", ["add", "--", path], root, ct);
                resolved.Add(path);
            }
            else if (have.Contains("2") && !have.Contains("3"))
            {
                await runner.RunCheckedAsync("git", ["rm", "-q", "-f", "--", path], root, ct);
                resolved.Add(path);
            }
        }
        return resolved;
    }

    /// <summary>
    /// A file both sides added has no base, and an IDE opens it as raw text with no merge view. The solution's side
    /// as the base gives the IDE its three panes: the result starts as the solution's own, and the template's side
    /// shows as the change that overwrites it. The merge is done when this runs; the base feeds the IDE alone, and a
    /// resolution or <c>git merge --abort</c> is the same as for any other conflict.
    /// </summary>
    private async Task GiveBothAddedABaseAsync(string root, CancellationToken ct)
    {
        var unmerged = (await PathsAsync(root, ["ls-files", "-u", "-z"], null, ct))
            .Select(e => e.Split('\t', 2)).Where(e => e.Length == 2)
            .Select(e => (Sides: e[0].Split(' ', 3), Path: e[1]))
            .ToList();
        var bothAdded = unmerged.Where(e => e.Sides[2] is "2"
            && unmerged.Any(o => o.Path == e.Path && o.Sides[2] is "3")
            && !unmerged.Any(o => o.Path == e.Path && o.Sides[2] is "1")).ToList();
        if (bothAdded.Count == 0)
        {
            return;
        }

        // The solution's side, mode and blob, as the base: one line per file for git update-index --index-info.
        var lines = bothAdded.Select(e => $"{e.Sides[0]} {e.Sides[1]} 1\t{e.Path}");
        await runner.RunCheckedAsync("git", ["update-index", "--index-info"], root, ct, input: string.Join('\n', lines) + "\n");
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*(global\s+)?using\s+[\w.]+\s*;\s*$")]
    private static partial System.Text.RegularExpressions.Regex AddedUsing();

    /// <summary>Whether the solution's side of a conflict changes nothing against the base but using lines and the blanks with them: the repair replaces usings of the namespaces the template gave up as well as it adds new ones.</summary>
    private async Task<bool> OnlyAddedUsingsAsync(string root, string path, CancellationToken ct)
    {
        var diff = await runner.RunAsync("git", ["diff", "--no-color", "--no-ext-diff", ":1:" + path, ":2:" + path], root, ct);
        if (diff.Code != 0)
        {
            return false;
        }

        var changed = false;
        var inHunk = false;
        foreach (var raw in diff.Output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                inHunk = true;
                continue;
            }

            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                inHunk = false;
                continue;
            }

            if (!inHunk)
            {
                continue;
            }

            if (line.StartsWith('-'))
            {
                changed = true;
                if (!AddedUsing().IsMatch(line[1..]))
                {
                    return false;
                }
            }
            else if (line.StartsWith('+'))
            {
                changed = true;
                if (line[1..] is { Length: > 0 } rest && !AddedUsing().IsMatch(rest))
                {
                    return false;
                }
            }
        }

        return changed;
    }

    /// <summary>
    /// A file the team removed whose change in the template is the style alone - line ends, spaces, a byte order
    /// mark - stays removed: git runs no merge driver for a file one side removed, and the conflict would mean nothing.
    /// </summary>
    private static bool OnlyRestyled(string path, string baseTree, string nextTree)
    {
        if (FileText.Read(baseTree, path) is not { } before || FileText.Read(nextTree, path) is not { } after)
        {
            return false;
        }

        return TextFinish.Of(path, before).SameTextAs(TextFinish.Of(path, after));
    }

    public Task StageAsync(string root, IReadOnlyList<string> paths, CancellationToken ct, bool force = false) => _git.StageAsync(root, paths, ct, force);

    /// <summary>
    /// The working branch and <see cref="Branch"/> back where they were before the run, in one step each. The tree was
    /// clean before the run - the merge by git refuses another - so a hard reset to that commit takes back the merge,
    /// the commit that adopted the base and every tracked file a later step changed or staged, and touches no file
    /// git does not track. What git refuses is named with the commands that do it by hand.
    /// </summary>
    public async Task AbortAsync(string root, CancellationToken ct)
    {
        if (_before is not { } before)
        {
            return;
        }

        string[] branch = before.Tip is null ? ["update-ref", "-d", BranchRef] : ["update-ref", BranchRef, before.Tip];
        var reset = await runner.RunAsync("git", ["reset", "-q", "--hard", before.Head], root, ct);
        var moved = await runner.RunAsync("git", branch, root, ct);
        if (new[] { reset, moved }.FirstOrDefault(r => r.Code != 0) is { } failed)
        {
            throw new InvalidOperationException(
                $"git could not put back the files, the commit and the branch of this run ({FirstLine(failed)}){await LockHintAsync(root, ct)}: run git reset --hard {before.Head} and git {string.Join(' ', branch)}.");
        }
    }

    /// <summary>A git the run stopped leaves its index locked, and every git command after it fails until the lock is removed.</summary>
    private async Task<string> LockHintAsync(string root, CancellationToken ct)
    {
        var path = await runner.RunAsync("git", ["rev-parse", "--git-path", IndexLock], root, ct);
        var lockFile = Path.Combine(root, path.Output.Trim());
        return path.Code == 0 && File.Exists(lockFile) ? $"; {lockFile} is left by a git that was stopped: remove it first" : "";
    }

    private sealed record Before(string Head, string? Tip);

    /// <summary>
    /// The options that give this merge <see cref="StyleMergeDriver"/>, and, with --conflict-style zdiff3, mark a
    /// conflict git writes itself with its base: an attributes file with the user's global attributes, then every
    /// path to the driver - the lowest place git reads attributes from, under the solution's own. -X theirs does not
    /// reach a driver, so the driver is told in its own words. git quotes %O, %A, %B and %P for the shell itself, so
    /// a path with a space comes whole and a quote around one would become part of it.
    /// </summary>
    private async Task<string[]> DriverConfigAsync(string root, bool preferTemplate, bool markBase, IReadOnlySet<string> protectedFromForce,
        IReadOnlySet<string> atomic, CancellationToken ct)
    {
        var attributes = Path.Combine(Folders.NewTemp("attributes"), "attributes");
        var global = await GlobalAttributesAsync(root, ct);
        var head = (global is null ? "" : await File.ReadAllTextAsync(global, ct) + "\n") + $"* merge={Driver}\n";
        // A file the registry protects has its own merge rule, written under the catch-all: git takes the last rule that
        // matches a path, so the driver for a protected file is started without --theirs, and a conflict in it stays
        // however --force was passed. A team's own .gitattributes wins over this file, as for any rule here.
        var protectedPaths = preferTemplate ? protectedFromForce.Order(StringComparer.Ordinal).ToList() : [];
        var kept = string.Concat(protectedPaths.Select(p => $"{AttributePath(p)} merge={KeptDriver}\n"));
        // An atomic file is never line-merged and never taken by a flag: its rules stand after the kept ones, and
        // git's last matching rule wins, so the strictest reading holds whatever --force was passed (ADR-010).
        var wholeCommand = $"{self} {StyleMergeDriver.Command} %O %A %B %P {StyleMergeDriver.WholeFlag}";
        var atomicRules = string.Concat(atomic.Order(StringComparer.Ordinal).Select(p => $"{AttributePath(p)} merge={WholeDriver}\n"));
        await File.WriteAllTextAsync(attributes, head + kept + atomicRules, ct);
        var command = $"{self} {StyleMergeDriver.Command} %O %A %B %P{(preferTemplate ? " " + StyleMergeDriver.TheirsFlag : "")}{(markBase ? " " + StyleMergeDriver.Zdiff3Flag : "")}";
        var keptCommand = $"{self} {StyleMergeDriver.Command} %O %A %B %P{(markBase ? " " + StyleMergeDriver.Zdiff3Flag : "")}";
        return ["-c",
            $"core.attributesFile={attributes.Replace('\\', '/')}",
            "-c",
            $"merge.{Driver}.name=dotskit, the three sides in the template's style",
            "-c",
            $"merge.{Driver}.driver={command}",
            "-c",
            $"merge.{KeptDriver}.name=dotskit, the three sides in the template's style, a conflict kept whatever --force says",
            "-c",
            $"merge.{KeptDriver}.driver={keptCommand}",
            "-c",
            $"merge.{WholeDriver}.name=dotskit, an atomic file taken whole or standing as one conflict",
            "-c",
            $"merge.{WholeDriver}.driver={wholeCommand}",
            .. markBase ? new[] { "-c", ConflictStyle } : []];
    }

    /// <summary>The driver of a file the registry keeps out of <c>--force</c>'s reach: the same merge, with no side preferred.</summary>
    private const string KeptDriver = Driver + "-kept";

    /// <summary>The driver of a file of the atomic class: no line merge - the file taken whole by one side or standing as one conflict.</summary>
    private const string WholeDriver = Driver + "-whole";

    /// <summary>
    /// A path as a pattern of <c>.gitattributes</c>: a slash at the start, and C-style quotes when it holds a space or a
    /// quote, since the file is read word by word and a pattern there is no path with a space in it unless quoted. The
    /// glob characters are escaped whatever the quoting: a path is a path, and a pattern that matches more than it is
    /// would give a file the driver of no entry of its own.
    /// </summary>
    private static string AttributePath(string path)
    {
        var escaped = path.Replace('\\', '/');
        foreach (var (from, to) in new[] { ("*", "\\*"), ("?", "\\?"), ("[", "\\["), ("]", "\\]") })
        {
            escaped = escaped.Replace(from, to);
        }

        return escaped.Any(c => c is ' ' or '\t' or '"' or '#') ? "\"/" + escaped.Replace("\"", "\\\"") + "\"" : "/" + escaped;
    }

    /// <summary>The user's global attributes file, as git finds it: core.attributesFile, else git/attributes of the XDG config.</summary>
    private async Task<string?> GlobalAttributesAsync(string root, CancellationToken ct)
    {
        var configured = await runner.RunAsync("git", ["config", "--path", "--get", "core.attributesFile"], root, ct);
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        var file = configured.Code == 0 ? configured.Output.Trim() : Path.Combine(config, GlobalAttributes);
        return File.Exists(file) ? file : null;
    }

    private async Task RefuseAMergeInProgressAsync(string root, CancellationToken ct)
    {
        if ((await runner.RunAsync("git", ["rev-parse", "-q", "--verify", "MERGE_HEAD"], root, ct)).Code == 0)
        {
            throw new InvalidOperationException("A git merge is in progress: commit it or run git merge --abort, then run the command again.");
        }
    }

    /// <summary>
    /// The tree was clean when the command started, but a person may have changed a file while the plan waited for a
    /// yes. The undo of a failed run is a hard reset, which would take such a change back, so the merge does not start
    /// over one.
    /// </summary>
    private async Task RefuseAChangedTreeAsync(string root, CancellationToken ct)
    {
        var changed = (await runner.RunCheckedAsync("git", ["status", "--porcelain"], root, ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (changed.Length > 0)
        {
            throw new InvalidOperationException(
                $"The working tree changed after the command started ({string.Join(", ", changed.Take(3).Select(l => l.Trim()))}{(changed.Length > 3 ? ", ..." : "")}): commit or stash the change, then run the command again. Nothing is merged.");
        }
    }

    /// <summary>
    /// The commit git merges over: the branch's tip when it is the base and the working branch has it; otherwise the
    /// base, committed on the tip (or as the first commit) and merged keeping the solution's files.
    /// </summary>
    private async Task<string> KnownBaseAsync(string root, string head, string? tip, TemplateCommit @base, CancellationToken ct)
    {
        var (tree, _) = await TreeAsync(root, @base.Tree, ct);
        if (tip is not null && await TreeOfAsync(root, tip, ct) == tree && await IsInHistoryAsync(root, tip, ct))
        {
            return tip;
        }

        var commit = await CommitTreeAsync(root, tree, tip, $"dotskit: the template {@base.Version}, the base of the solution", ct);
        await AdoptAsync(root, head, commit, $"dotskit: the solution is of the template {@base.Version}", ct);
        return commit;
    }

    /// <summary>
    /// What <c>git merge -s ours</c> makes, made by plumbing: a commit of the working branch's own tree with
    /// <paramref name="commit"/> as its second parent, and the branch moved to it from <paramref name="head"/>, the
    /// commit the run started from, so a commit made in between is refused, not taken back by an undo. No file and no
    /// index entry changes, and no commit hook of the team runs: a commit-msg hook that refuses dotskit's message would
    /// otherwise stop every first run. The commit is not signed, as the commits of the branch are not.
    /// </summary>
    private async Task AdoptAsync(string root, string head, string commit, string message, CancellationToken ct)
    {
        var tree = (await runner.RunCheckedAsync("git", ["rev-parse", head + "^{tree}"], root, ct)).Trim();
        var identity = await Git.IdentityArgsAsync(runner, root, ct);
        var merge = (await runner.RunCheckedAsync("git", [.. identity, "commit-tree", tree, "-p", head, "-p", commit, "-m", message], root, ct)).Trim();
        await runner.RunCheckedAsync("git", ["update-ref", "-m", message, "HEAD", merge, head], root, ct);
    }

    /// <summary>The template's output committed on <paramref name="parent"/>; what the tree left out is kept for the writer.</summary>
    private async Task<string> CommitAsync(string root, string folder, string parent, string message, CancellationToken ct)
    {
        var (tree, leftOut) = await TreeAsync(root, folder, ct);
        LeftOut = leftOut;
        return await CommitTreeAsync(root, tree, parent, message, ct);
    }

    private async Task<string> CommitTreeAsync(string root, string tree, string? parent, string message, CancellationToken ct)
    {
        var identity = await Git.IdentityArgsAsync(runner, root, ct);
        return (await runner.RunCheckedAsync("git", [.. identity, "commit-tree", tree, .. parent is null ? [] : new[] { "-p", parent }, "-m", message], root, ct)).Trim();
    }

    /// <summary>
    /// The tree of a folder the template generated, written by an index of its own: the solution's own index and
    /// files are not touched. A path the solution's git ignores, by any of its rules, and All.sln are left out, and
    /// named: the files of the folder the tree does not have.
    /// </summary>
    private async Task<(string Tree, IReadOnlySet<string> LeftOut)> TreeAsync(string root, string folder, CancellationToken ct)
    {
        var work = Folders.NewTemp("template-tree");
        var index = new Dictionary<string, string> { [IndexVariable] = Path.Combine(work, "index") };
        var gitDir = (await runner.RunCheckedAsync("git", ["rev-parse", "--absolute-git-dir"], root, ct)).Trim();
        await runner.RunCheckedAsync("git", ["--git-dir", gitDir, "--work-tree", folder, "add", "-A", "--", "."], folder, ct, index);
        var ignored = await PathsAsync(root, ["ls-files", "-z", "--cached", "--ignored", "--exclude-standard"], index, ct);
        var left = (await PathsAsync(root, ["ls-files", "-z"], index, ct)).Where(IsNotTheTemplates).Concat(ignored).Distinct().ToList();
        await _git.RemoveCachedAsync(root, left, index, ct);

        var inTree = (await PathsAsync(root, ["ls-files", "-z"], index, ct)).ToHashSet(StringComparer.Ordinal);
        var tree = (await runner.RunCheckedAsync("git", ["write-tree"], root, ct, index)).Trim();
        return (tree, Folders.RelativeFiles(folder).Where(f => !inTree.Contains(f)).ToHashSet(StringComparer.Ordinal));
    }

    private async Task<string?> TipAsync(string root, CancellationToken ct)
    {
        var tip = await runner.RunAsync("git", ["rev-parse", "-q", "--verify", BranchRef], root, ct);
        return tip.Code == 0 ? tip.Output.Trim() : null;
    }

    private async Task<string> TreeOfAsync(string root, string commit, CancellationToken ct) =>
        (await runner.RunCheckedAsync("git", ["rev-parse", commit + "^{tree}"], root, ct)).Trim();

    private async Task<bool> IsInHistoryAsync(string root, string commit, CancellationToken ct) =>
        (await runner.RunAsync("git", ["merge-base", "--is-ancestor", commit, "HEAD"], root, ct)).Code == 0;

    /// <summary>
    /// All.sln, every file the plan hands to the tool to write, and what the tool never counts as the template's files:
    /// build output, the manifest. A file named by the plan's registry as structural-aggregator is the tool's, whatever
    /// its folder - the class is the word, not the path (ADR-010).
    /// </summary>
    private bool IsNotTheTemplates(string path) =>
        Layout.IsMainSolutionFile(path)
        || _writtenByTheTool.Contains(path)
        || path.Split('/').Any(Layout.Ignored.Contains);

    private async Task<IReadOnlyList<string>> PathsAsync(string root, IReadOnlyList<string> args, IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct) =>
        (await runner.RunCheckedAsync("git", args, root, ct, environment)).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static string FirstLine(ProcessResult result) =>
        (string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error).Trim().Split('\n')[0];
}
