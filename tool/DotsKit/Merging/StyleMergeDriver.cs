namespace DotsKit.Merging;

/// <summary>
/// The merge driver git runs for a file both the solution and the template changed, in the merge of
/// <see cref="GitTemplateMerge"/>: <c>dotskit merge-driver %O %A %B %P</c>. It brings the three sides to
/// <see cref="TextFinish"/> and merges them by the same rule, so a change of the template's style alone
/// conflicts with nothing the team wrote, in either mode. The result goes into %A, the solution's side, as git asks;
/// a conflict is marked in it and the exit code says there is one, and git lists the file as unmerged for the IDE.
/// A driver, and not <c>git merge -X renormalize</c> with a clean filter, which was tried on 29.10.2026 and merges
/// the three sides as well: with core.autocrlf=true the filter makes a clean working tree look changed to git, and
/// the merge refuses to start. A driver sees the three sides as files of their own and never the working tree.
/// </summary>
internal sealed class StyleMergeDriver(ITextMerger merger)
{
    public const string Command = "merge-driver";

    /// <summary>The driver's last argument when the command takes the template's side in a conflict (--force).</summary>
    public const string TheirsFlag = "--theirs";

    /// <summary>The driver's argument when a conflict is marked with its base, as zdiff3 writes it (--conflict-style zdiff3).</summary>
    public const string Zdiff3Flag = "--zdiff3";

    /// <summary>The driver's argument for a file of the atomic class (ADR-010): no line merge - the file is taken
    /// whole by one side or stands as one conflict, whatever the flags say.</summary>
    public const string WholeFlag = "--whole";

    private const int Merged = 0;
    private const int Conflicted = 1;

    /// <param name="args">The base, the solution's and the template's file, the path in the solution, and the flags:
    /// <see cref="TheirsFlag"/> and <see cref="Zdiff3Flag"/> for the styled merge, or <see cref="WholeFlag"/> alone
    /// for the atomic one.</param>
    /// <param name="ct">Cancels the merge.</param>
    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        if (args.Count is < 4 or > 6)
        {
            throw new ArgumentException($"dotskit {Command} is run by git as {Command} %O %A %B %P [{TheirsFlag}|{Zdiff3Flag}|{WholeFlag}]; it is not a command to run by hand.");
        }

        var path = args[3];
        var flags = args.Skip(4).ToHashSet(StringComparer.Ordinal);
        var unknown = flags.Except([TheirsFlag, Zdiff3Flag, WholeFlag]).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException($"dotskit {Command} does not take {string.Join(' ', unknown)}.");
        }

        if (flags.Contains(WholeFlag))
        {
            if (flags.Count > 1)
            {
                throw new ArgumentException($"dotskit {Command} takes no other flag with {WholeFlag}.");
            }

            return await RunWholeAsync(args, ct);
        }

        var (@base, solution, template) = (Read(args[0]), Read(args[1]), Read(args[2]));
        // A binary side is not text to merge: git keeps the solution's side and lists the file as unmerged.
        if (@base.IsBinary || solution.IsBinary || template.IsBinary)
        {
            return Conflicted;
        }

        (@base, solution, template) = (TextFinish.Of(path, @base), TextFinish.Of(path, solution), TextFinish.Of(path, template));
        // A project file merges by its XML, not by its lines: a permutation of two blocks of ProjectReference, which a
        // line merge cannot settle, is no conflict when the XML one can (ADR-010, composable).
        if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            if (ProjectXmlMerge.Of(LineEndings.ToLf(solution.Text), LineEndings.ToLf(@base.Text), LineEndings.ToLf(template.Text), out var xmlConflicts) is { } merged)
            {
                await File.WriteAllBytesAsync(args[1], (solution with { Text = LineEndings.Apply(merged, LineEndings.Of(solution.Text)) }).ToBytes(), ct);
                return xmlConflicts == 0 ? Merged : Conflicted;
            }
        }

        var result = await merger.MergeAsync(LineEndings.ToLf(solution.Text), LineEndings.ToLf(@base.Text), LineEndings.ToLf(template.Text),
            flags.Contains(TheirsFlag), flags.Contains(Zdiff3Flag), ct);
        if (result.Failure is not null)
        {
            throw new InvalidOperationException(
                $"git could not merge {path}: {result.Failure}. The file holds the solution's side: take the template's with git checkout --theirs -- {path}, or merge it by hand.");
        }

        // The merged text in the line ends of the solution's side, as the tool writes it.
        await File.WriteAllBytesAsync(args[1], (solution with { Text = LineEndings.Apply(result.Text, LineEndings.Of(solution.Text)) }).ToBytes(), ct);
        // --force: the merge that started this driver names each file whose conflict took the template's lines.
        if (flags.Contains(TheirsFlag) && result.Taken > 0
            && Environment.GetEnvironmentVariable(GitTemplateMerge.TakenReportVariable) is { Length: > 0 } report)
        {
            await File.AppendAllTextAsync(report, path + "\n", ct);
        }
        return result.Conflicts == 0 ? Merged : Conflicted;
    }

    /// <summary>
    /// The atomic merge (ADR-010): no line merge, the file taken whole or standing as one conflict. A side that did
    /// not change against the base is the other side's to take; sides that both changed leave the file as one
    /// conflict of two whole sides, for a person who takes one of them - and no flag takes it for them.
    /// </summary>
    private static async Task<int> RunWholeAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var (@base, solution, template) = (Read(args[0]), Read(args[1]), Read(args[2]));
        // A binary or non-UTF8 side has no text to compare: the file keeps the solution's side and stands as one
        // conflict, as the styled path keeps it - a whole side would be taken silently and the other lost.
        if (@base.IsBinary || solution.IsBinary || template.IsBinary)
        {
            return Conflicted;
        }

        // Template did not change (or both sides made the same change): keep solution's side as-is.
        if (solution.Text == template.Text || @base.Text == template.Text)
        {
            return Merged;
        }

        // Solution did not change: take the template's side whole.
        if (@base.Text == solution.Text)
        {
            await File.WriteAllBytesAsync(args[1], template.ToBytes(), ct);
            return Merged;
        }

        var nl = LineEndings.Of(solution.Text);
        var conflict = $"<<<<<<< solution{nl}{solution.Text}{nl}======={nl}{template.Text}{nl}>>>>>>> template{nl}";
        await File.WriteAllBytesAsync(args[1], (solution with { Text = conflict }).ToBytes(), ct);
        return Conflicted;
    }

    /// <summary>A side git gave as a file; an empty one when the side has no such file, as for a file both added.</summary>
    private static FileText Read(string file) => FileText.Read(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileName(file)) ?? new(string.Empty, false);
}
