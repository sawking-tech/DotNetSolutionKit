using DotsKit.Io;

namespace DotsKit.Ignoring;

/// <summary>
/// A set of patterns git reads for a folder of the solution: the lines as the file states them, comments and blanks
/// among them, so the line git reports is the line a person reads.
/// </summary>
/// <param name="Source">The folder the patterns act on, relative to the solution's root with forward slashes; empty at the root.</param>
/// <param name="Lines">The lines in the order they stand.</param>
internal sealed record PatternFile(string Source, IReadOnlyList<string> Lines);

/// <summary>One candidate a pattern answers to: the pattern git read, the folder of the file it sits in, its line, and the path it decided.</summary>
/// <param name="Pattern">The pattern as git read it, a line starting with <c>!</c> keeping it.</param>
/// <param name="Source">The folder the patterns act on, relative to the solution's root; empty at the root.</param>
/// <param name="Line">The line of the file the pattern is on, from one.</param>
/// <param name="Path">The candidate, relative to the solution's root with forward slashes.</param>
internal sealed record PatternMatch(string Pattern, string Source, int Line, string Path);

/// <summary>
/// The candidates a set of patterns answers to, matched by git itself: the lines are written into an empty repository
/// of the tool's own as <c>.gitignore</c> files, at the folders they act on, and <c>git check-ignore --no-index
/// --stdin</c> names the candidates one of them matches, with the file and the line that decided each. git then owns
/// the whole semantics: a pattern acts on the subtree of its folder, a deeper file overrides a higher one, a later line
/// overrides an earlier one, a pattern with no slash matches at any depth, and <c>!</c> cancels. The repository is
/// empty and of the tool's own, so neither the solution's <c>.gitignore</c> nor its config reaches the match, and a
/// solution outside git reads its patterns the same way. Nothing of the solution is touched and no file of it is
/// written. Every git command here is listed in docs/getting-started/tool.md, "What dotskit runs in git": a command
/// added or changed here goes there too.
/// </summary>
/// <param name="runner">Runs git.</param>
/// <param name="workspace">Optional scoped workspace for temporary pattern repositories; falls back to process run folder.</param>
internal sealed class GitPatterns(IProcessRunner runner, IRunWorkspace? workspace = null) : IGitPatterns
{
    public async Task<IReadOnlyList<PatternMatch>> MatchAsync(string root, IReadOnlyList<PatternFile> files, IReadOnlyList<string> candidates, CancellationToken ct)
    {
        if (files.Count == 0 || candidates.Count == 0)
        {
            return [];
        }

        var temp = workspace?.NewTemp("patterns") ?? Folders.NewTemp("patterns");
        try
        {
            var repository = Path.Combine(temp, "repository");
            Directory.CreateDirectory(repository);
            await runner.RunCheckedAsync("git", ["init", "-q", "."], repository, ct);
            foreach (var file in files)
            {
                var folder = file.Source.Length == 0 ? repository : Path.Combine(repository, file.Source);
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(Path.Combine(folder, ".gitignore"), string.Join('\n', file.Lines), ct);
            }

            var listed = await runner.RunAsync("git", ["check-ignore", "--no-index", "-v", "-z", "--stdin"], repository, ct,
                input: string.Join('\0', candidates) + '\0');
            // check-ignore exits with 1 when none of the candidates matches, which is not a failure.
            return listed.Code switch
            {
                0 => Parse(repository, listed.Output),
                1 => [],
                _ => throw new InvalidOperationException($"git could not read the patterns: {listed.Error.Trim()}"),
            };
        }
        finally
        {
            try
            {
                Folders.DeleteTree(temp);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// git's -z output with -v: source, line, pattern, path per match, each ended by NUL. The source is the
    /// <c>.gitignore</c> the tool wrote, which is the folder of the patterns it came from.
    /// </summary>
    private static List<PatternMatch> Parse(string repository, string output)
    {
        var fields = output.Split('\0', StringSplitOptions.None);
        List<PatternMatch> matches = [];
        // The last field is empty after the final NUL; a group is four fields.
        for (var i = 0; i + 3 < fields.Length; i += 4)
        {
            if (fields[i].Length == 0 || !int.TryParse(fields[i + 1], System.Globalization.CultureInfo.InvariantCulture, out var line))
            {
                break;
            }

            matches.Add(new PatternMatch(fields[i + 2], SourceOf(repository, fields[i]), line, fields[i + 3]));
        }

        return matches;
    }

    /// <summary>The folder of the file git read, relative to the solution's root; empty at the root.</summary>
    private static string SourceOf(string repository, string source)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(repository, source)))!;
        var relative = Path.GetRelativePath(repository, folder).Replace('\\', '/');
        return relative == "." ? "" : relative;
    }
}

/// <summary>
/// The matcher of <see cref="PatternFile"/>s: git in production, the decisions of the callers alone in a test that
/// needs no repository.
/// </summary>
internal interface IGitPatterns
{
    /// <summary>
    /// The candidates the patterns match, with the pattern that decided each, relative to the root with forward slashes.
    /// </summary>
    /// <param name="root">The solution's root the candidates are relative to; the tool reads no file of it.</param>
    /// <param name="files">The patterns, by the folder each set acts on.</param>
    /// <param name="candidates">The paths to match, relative to the root with forward slashes.</param>
    /// <param name="ct">Cancels the match.</param>
    Task<IReadOnlyList<PatternMatch>> MatchAsync(string root, IReadOnlyList<PatternFile> files, IReadOnlyList<string> candidates, CancellationToken ct);
}
