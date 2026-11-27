using DotsKit.Io;

namespace DotsKit.Ignoring;

/// <summary>
/// The candidates a set of <c>.dotskitignore</c> files answer to, matched by git itself (<see cref="GitPatterns"/>).
/// A file goes to git as it stands but for its pins, which git knows nothing of, so the line git reports is the line of
/// the file the team edits.
/// </summary>
/// <param name="runner">Runs git.</param>
internal sealed class GitIgnorePatterns(IProcessRunner runner) : IIgnorePatterns
{
    private readonly GitPatterns _patterns = new(runner);

    public async Task<IReadOnlyList<IgnoreMatch>> MatchAsync(string root, IReadOnlyList<DotskitIgnore> files, IReadOnlyList<string> candidates, CancellationToken ct)
    {
        var matches = await _patterns.MatchAsync(root, [.. files.Select(WithoutPins)], candidates, ct);
        return [.. matches.Select(m => new IgnoreMatch(m.Pattern, m.Source, m.Line, m.Path))];
    }

    /// <summary>
    /// A file of the solution with every line kept where it stands, a comment and a blank too: the only change a line
    /// takes is the pin, which is cut from it, so git reads the pattern the team wrote.
    /// </summary>
    private static PatternFile WithoutPins(DotskitIgnore file)
    {
        var lines = file.Text.Split('\n');
        foreach (var rule in file.Rules.Where(r => r.Pin is not null))
        {
            lines[rule.Line - 1] = rule.Pattern;
        }

        return new PatternFile(file.Source, lines);
    }
}

/// <summary>One candidate a rule of a file answers to: the rule's text, the file it sits in, its line, and the path it decided.</summary>
/// <param name="Pattern">The rule as git read it, a line starting with <c>!</c> keeping it and the pin not a part of it.</param>
/// <param name="Source">The folder of the <c>.dotskitignore</c> the rule sits in, relative to the solution's root; empty at the root.</param>
/// <param name="Line">The line of that file the rule is on.</param>
/// <param name="Path">The candidate, relative to the solution's root with forward slashes.</param>
internal sealed record IgnoreMatch(string Pattern, string Source, int Line, string Path);
