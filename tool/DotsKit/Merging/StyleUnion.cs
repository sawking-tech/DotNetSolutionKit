namespace DotsKit.Merging;

/// <summary>
/// The template's style united with the team's own: the template's rules, then the solution's root
/// <c>.editorconfig</c> after them, so the team's rule wins where both name one. The union is the file the formatter
/// reads for the merge, and it is read at the default severity threshold - <c>warning</c> and above - so the rules
/// that decide the layout are raised to it, whichever side stated them lower: a rule left at <c>suggestion</c> is
/// not applied at all, and the two sides of the merge then disagree on the very thing the union is meant to settle.
/// </summary>
internal static class StyleUnion
{
    /// <summary>The file a folder of the tool's own is formatted by; no other name is read by <c>dotnet format</c>.</summary>
    public const string FileName = ".editorconfig";

    /// <summary>
    /// The rules that lay code out, raised to <c>warning</c> in the union: the usings, the braces of a body, the
    /// namespace, the blank lines and the layout itself. A rule that renames - IDE1006 and the naming rules - stays
    /// where its owner put it: a formatter that renames identifiers would change the template's code into a rename
    /// the merge reports as the template's.
    /// </summary>
    private static readonly HashSet<string> LayoutRules = new(StringComparer.OrdinalIgnoreCase)
    {
        "IDE0005", "IDE0011", "IDE0055", "IDE0160", "IDE0161",
        "IDE2000", "IDE2001", "IDE2002", "IDE2003", "IDE2004", "IDE2005", "IDE2006",
    };

    /// <summary>The severities the formatter applies at its default threshold; anything lower is not applied.</summary>
    private static readonly HashSet<string> Applied = new(StringComparer.OrdinalIgnoreCase) { "warning", "error" };

    private const string Warning = "warning";

    /// <summary>The union of <paramref name="template"/> and <paramref name="team"/>, the team's rules last and winning.</summary>
    /// <param name="template">The template's style, as the repository holds it.</param>
    /// <param name="team">The solution's root .editorconfig; null when it has none.</param>
    public static string Of(string template, string? team)
    {
        var ours = string.Join('\n', Raised(Lines(LineEndings.ToLf(template)), fromTeam: false)).TrimEnd('\n');
        if (string.IsNullOrWhiteSpace(team))
        {
            return ours + "\n";
        }

        // One tree has one root, and the template's line states it.
        var theirs = Lines(LineEndings.ToLf(team)).Where(line => !IsRootDirective(line));
        var theirsText = string.Join('\n', Raised([.. theirs], fromTeam: true)).TrimStart('\n').TrimEnd('\n');
        return ours + "\n\n" + theirsText + "\n";
    }

    /// <summary>
    /// The lines with the layout rules raised to <c>warning</c>. A line of the team's file that states a severity
    /// below <c>warning</c> on a rule the tool does not know is left out: it would otherwise be the last word on a
    /// rule the merge does not read.
    /// </summary>
    private static IEnumerable<string> Raised(IEnumerable<string> lines, bool fromTeam) =>
        fromTeam ? lines.Where(Kept).Select(Raise) : lines.Select(Raise);

    private static bool Kept(string line)
    {
        var (rule, severity) = SeverityOf(line);
        return (rule is not null && LayoutRules.Contains(rule)) || severity is null || Applied.Contains(severity);
    }

    private static string Raise(string line)
    {
        var (rule, severity) = SeverityOf(line);
        if (severity is null || !LayoutRules.Contains(rule ?? ""))
        {
            return line;
        }

        // Replace only the severity value after '=' so words in comments or keys are untouched.
        var eq = line.IndexOf('=');
        return eq < 0 ? line : line[..(eq + 1)] + line[(eq + 1)..].Replace(severity, Warning, StringComparison.Ordinal);
    }

    private static bool IsRootDirective(string line)
    {
        var trimmed = line.Trim();
        var eq = trimmed.IndexOf('=');
        return eq > 0 && string.Equals(trimmed[..eq].Trim(), "root", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The rule an <c>.editorconfig</c> line states the severity of, and the severity; null when it states none.</summary>
    private static (string? Rule, string? Severity) SeverityOf(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('#') || !trimmed.Contains('='))
        {
            return (null, null);
        }

        var (key, value) = (trimmed[..trimmed.IndexOf('=')].Trim(), trimmed[(trimmed.IndexOf('=') + 1)..].Trim());
        // dotnet_diagnostic.<rule>.severity = <severity>
        if (key.StartsWith("dotnet_diagnostic.", StringComparison.OrdinalIgnoreCase) && key.EndsWith(".severity", StringComparison.OrdinalIgnoreCase))
        {
            var rule = key["dotnet_diagnostic.".Length..^".severity".Length];
            return (rule, Known(value) ? value : null);
        }

        // <option> = <value>:<severity>
        var colon = value.LastIndexOf(':');
        if (colon > 0 && Known(value[(colon + 1)..]))
        {
            return (null, value[(colon + 1)..]);
        }

        return (null, null);
    }

    private static bool Known(string severity) =>
        severity.ToLowerInvariant() is "none" or "silent" or "suggestion" or "warning" or "error";

    private static string[] Lines(string text) =>
        text.TrimEnd('\n').Split('\n');
}
