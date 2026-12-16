using DotsKit.Io;
using DotsKit.Solutions;

namespace DotsKit.Core.Planning;

/// <summary>
/// What a person is told when neither knowledge nor inference covers a red check (ADR-010, phase 2e): a known hint by the
/// kind of error - comment this line out, the error goes away - rather than the bare list of errors. An error the set
/// does not know prints nothing, so a hint is never a guess.
/// </summary>
internal static class Advice
{
    /// <summary>A hint for the errors of the union of these builds: one line per kind, each with the files it speaks of.</summary>
    public static IEnumerable<string> Of(ProcessResult build) =>
        For(BuildErrors.Parse(build.Output));

    /// <summary>A hint for the parsed errors, one per kind the set knows; an empty list when no error is known.</summary>
    public static IEnumerable<string> For(IReadOnlyList<BuildError> errors) =>
        Rules.Where(rule => errors.Any(rule.Matches)).Select(rule => rule.Say(errors.Where(rule.Matches).ToList()));

    /// <summary>A known hint: the errors it covers, and the line a person is told about them.</summary>
    private sealed record Rule(Func<BuildError, bool> Matches, Func<IReadOnlyList<BuildError>, string> Say);

    // Each rule is a kind of break the template's own changes cause: the code the team wrote met a type, a file or a
    // setting that moved, or a conflict marker stands in a file. The hint names what to do, and the file it speaks of,
    // so following it takes a person to the line rather than to a search.
    private static readonly Rule[] Rules =
    [
        // A conflict marker git left in a file the build reads: MSBuild reports it where the marker stands.
        new(e => e.Message.Contains("CS8300", StringComparison.Ordinal) || e.Code == "CS8300",
            e => $"A conflict marker stands in {string.Join(", ", Files(e))}: resolve the conflict, then git commit; "
                + "git merge --abort undoes the merge and brings the solution back."),

        // An attribute the code keeps on a member the template renamed or moved: the attribute names the old type.
        new(e => e.Code is "CS0246" or "CS0234" && e.Message.Contains("attribute", StringComparison.OrdinalIgnoreCase),
            e => $"An attribute names a type the template moved, in {string.Join(", ", Files(e))}: add the using of the type's new "
                + "namespace, or comment the attribute out - the error goes away and the member stays."),

        // A nullable warning turned to an error by the team's settings: the template's own code now writes what its
        // project's nullable setting refuses. Nothing moved for it, so the hint speaks of the code the error names.
        new(e => e.Code.StartsWith("CS86", StringComparison.Ordinal) || e.Code == "CS8600" || e.Code == "CS8602",
            e => $"The nullable setting of this project is stricter than the template's, and {string.Join(", ", Files(e))} does not "
                + "satisfy it: comment the line's warning out with #pragma warning disable, or set <Nullable> to the template's in the project."),

        // A package the solution removed while a project of the team's still names it: the type is not found because
        // the package is no longer restored.
        new(e => e.Code is "CS0006" or "CS0246" && e.Message.Contains("could not be found", StringComparison.OrdinalIgnoreCase),
            e => $"A package the solution dropped is still used in {string.Join(", ", Files(e))}: add it back to the project, "
                + "or take the template's replacement; the upgrade's report names the packages it removed."),

        // A file the template deleted while the solution's .sln still lists its project: the build finds no project.
        new(e => e.Code is "MSB3202" or "MSB4025",
            e => $"A project the template removed is still named in the solution, and {string.Join(", ", Files(e))} points at it: "
                + "run dotnet sln remove on it, or restore the project from git and .dotskitignore its path before the next upgrade."),
    ];

    private static IReadOnlyList<string> Files(IReadOnlyList<BuildError> errors) =>
        [.. errors.Select(e => e.File.Replace('\\', '/')).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(5)];
}
