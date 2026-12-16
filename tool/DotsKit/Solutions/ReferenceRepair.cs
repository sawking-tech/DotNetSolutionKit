using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;

namespace DotsKit.Solutions;

/// <summary>
/// Writes the repairs into the files' text: a reference into its project (<see cref="ProjectReferences"/>), with no
/// MSBuild to evaluate it, so a props file left in conflict stops nothing; a using and a name into the source.
/// </summary>
internal interface IRepairWriter
{
    /// <summary>Applies the repairs and returns those that changed a file: a using or a reference there already is no change.</summary>
    Task<IReadOnlyList<Repair>> ApplyAsync(IReadOnlyList<Repair> repairs, CancellationToken ct);
}

internal sealed class RepairWriter : IRepairWriter
{
    public Task<IReadOnlyList<Repair>> ApplyAsync(IReadOnlyList<Repair> repairs, CancellationToken ct)
    {
        var applied = new List<Repair>();
        foreach (var repair in repairs)
        {
            var did = repair switch
            {
                // A project the team removed, on either end, gets no reference.
                AddReference r => File.Exists(r.Referenced) && Edit(r.Project, text => ProjectReferences.Add(text, r.Project, r.Referenced)),
                RemoveReference r => Edit(r.Project, text => ProjectReferences.Remove(text, r.Project, r.Referenced)),
                CentralizeVersion c => PackageUpdates.CentralVersions.Apply(c),
                AddUsing u => Edit(u.File, text => UsingLines.Add(text, u.Namespace)),
                ReplaceUsing u => Edit(u.File, text => UsingLines.Replace(text, u.Namespace, u.With)),
                ReplaceQualified q => Edit(q.File, text => QualifiedNames.Replace(text, q.Namespace, q.Type, q.With)),
                _ => false,
            };
            if (did)
            {
                applied.Add(repair);
            }
        }
        return Task.FromResult<IReadOnlyList<Repair>>(applied);
    }

    private static bool Edit(string file, Func<string, string> edit)
    {
        var text = FileText.Read(Path.GetDirectoryName(file), Path.GetFileName(file));
        if (text is null || text.IsBinary)
        {
            return false;
        }

        var edited = edit(text.Text);
        if (edited == text.Text)
        {
            return false;
        }

        Folders.WriteWhole(file, (text with { Text = edited }).ToBytes());
        return true;
    }
}

/// <summary>What the repair did: the last build, the repairs that changed a file, why it stopped when a write failed, and any notes for the user.</summary>
internal sealed record RepairResult(ProcessResult Build, IReadOnlyList<Repair> Applied, string? Stopped, IReadOnlyList<string>? Notes = null)
{
    public IReadOnlyList<string> AllNotes => Notes ?? [];

    public void Deconstruct(out ProcessResult build, out IReadOnlyList<Repair> applied, out string? stopped) =>
        (build, applied, stopped) = (Build, Applied, Stopped);
}

/// <summary>Repairs references and usings for types moved by the template before and after a build.</summary>
internal interface IReferenceRepair
{
    Task<RepairResult> RunAsync(string root, TypeMap map, ProcessResult build, CancellationToken ct, IReadOnlySet<string>? held = null,
        Func<IReadOnlyList<Repair>, bool>? agree = null, Func<IReadOnlyList<Repair>, int, Task>? commit = null);

    Task<IReadOnlyList<Repair>> ApplyAsync(IReadOnlyList<Repair> repairs, CancellationToken ct);

    Task<IReadOnlyList<Repair>> BeforeBuildAsync(string root, TypeMap map, IReadOnlyList<string> conflicts, CancellationToken ct,
        Func<string, bool>? ofThisStepOnly = null, IReadOnlySet<string>? held = null, List<string>? notes = null);
}

/// <summary>
/// After a build that fails, repairs the references and usings of the types the template moved and builds again,
/// round after round, while each round finds a repair it has not made: a project that builds lets the projects
/// that use it show their own errors in the next round (#117). It runs after the plan is written, so a write that
/// fails stops the repair and is reported, and what is written stays for git to show.
/// </summary>
internal sealed class ReferenceRepair(IRepairWriter writer, IBuilder builder, ISolutionTypes solutionTypes) : IReferenceRepair
{
    /// <summary>Repairs a build that fails, round after round.</summary>
    /// <param name="root">The solution's root.</param>
    /// <param name="map">The types the template moved.</param>
    /// <param name="build">The build that failed.</param>
    /// <param name="ct">Cancels the repair.</param>
    /// <param name="held">
    /// The paths <c>.dotskitignore</c> holds, relative to the root: a repair that would write one is left to the team,
    /// since the upgrade writes no line of a held file.
    /// </param>
    /// <param name="agree">
    /// A person's word on the repairs of a round (ADR-010): the errors show where a type went, but the edit is a
    /// derivation, so a round is written only once this says yes; null writes it. A no ends the repair, and what is
    /// written stays: the plan is written, the code is not.
    /// </param>
    /// <param name="commit">
    /// Writes the round's repairs as one commit of their own (ADR-010, the compensation queue), after the build that
    /// followed them: a revert of the round leaves the rounds before it, and a later one is taken from what it wrote.
    /// Null keeps the round in the tree, for a caller whose run commits the part as one.
    /// </param>
    public async Task<RepairResult> RunAsync(string root, TypeMap map, ProcessResult build, CancellationToken ct, IReadOnlySet<string>? held = null,
        Func<IReadOnlyList<Repair>, bool>? agree = null, Func<IReadOnlyList<Repair>, int, Task>? commit = null)
    {
        var made = new HashSet<Repair>();
        var applied = new List<Repair>();
        var notes = new List<string>();
        // The solution is read once, before the first round: the index of its types does not change with a repair, and
        // the graph changes only by the references the rounds write - added to it in memory (SolutionGraph.With), not
        // read again from the tree. Reading both per round cost 1.9 s on a 34-project solution, every round.
        var types = solutionTypes.Of(root);
        var graph = types.Graph;
        // A round can only open the errors of the projects below the one it repaired, so no solution needs more
        // rounds than it has projects: the bound is derived, not guessed. Never below two, though: one repair can
        // uncover a second error in the same project - a namespace fault hiding a type fault - and stopping after
        // one round would report a solution a second round settles.
        var rounds = Math.Max(2, types.Files.Count(f => f.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase)));
        var round = 0;
        var advised = new HashSet<string>(StringComparer.Ordinal);
        for (; round < rounds && build.Code != 0; round++)
        {
            // The build names the files of every project of All.sln: one of them outside the solution, reached
            // through a link or added by the team from elsewhere, is not the solution's to repair. A file of a part
            // not merged yet is repaired too: an error of it means the type's new home is merged already, and the
            // merge of its own part brings both sides in line with the repair.
            var parsed = BuildErrors.Parse(build.Output);
            foreach (var note in MissingReferenceRepairs.Advise(parsed, map))
            {
                if (advised.Add(note))
                {
                    notes.Add(note);
                }
            }

            var repairs = ReferenceRepairs.Decide(parsed, map, root, TextOf)
                .Concat(MissingReferenceRepairs.Of(parsed, map, types.Index, graph, root))
                .Where(r => !made.Contains(r) && Folders.IsInside(root, RepairReport.FileOf(r)) && !HeldFiles.Holds(root, held, RepairReport.FileOf(r)))
                .ToList();
            if (repairs.Count == 0)
            {
                break;
            }

            if (agree is not null && !agree(repairs))
            {
                return new(build, applied, "a derived repair needs a person's word, and it was not given", notes);
            }

            try
            {
                applied.AddRange(await writer.ApplyAsync(repairs, ct));
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                return new(build, applied, e.Message.Split('\n')[0].Trim(), notes);
            }
            made.UnionWith(repairs);
            graph = SolutionGraph.With(graph, repairs, root);
            build = await builder.BuildAsync(root, ct);
            if (commit is not null && applied.Count > 0)
            {
                await commit(applied, round);
            }
        }

        // The rounds ran out with the build still red: the repair stops here and says so, with what it left, rather
        // than looking like a repair that found nothing more to do.
        var stopped = round >= rounds && build.Code != 0
            ? $"{rounds} rounds of repair, one per project, and the build still fails: what is left is not a reference or a using the tool knows; {applied.Count} repair(s) are written, and the errors by project follow."
            : null;
        if (stopped is { } why)
        {
            notes.Add(why);
        }

        return new(build, applied, stopped, notes);
    }

    private static string TextOf(string file) => File.Exists(file) ? File.ReadAllText(file) : "";

    /// <summary>Applies repairs decided elsewhere, as the template's frame of references; returns those that changed a file.</summary>
    public Task<IReadOnlyList<Repair>> ApplyAsync(IReadOnlyList<Repair> repairs, CancellationToken ct) =>
        repairs.Count == 0 ? Task.FromResult<IReadOnlyList<Repair>>([]) : writer.ApplyAsync(repairs, ct);

    /// <summary>
    /// Before any build: every using of the solution's code that names a namespace the template gave up is replaced
    /// by where its types went, and the project gets their projects, from the text alone. A build then has less to
    /// find, often nothing. A file left in conflict, or of a project left in conflict, waits for its resolution and
    /// the build. Returns the repairs that changed a file.
    /// </summary>
    /// <param name="root">The solution's root.</param>
    /// <param name="map">The types the template moved between the solution's version and the next.</param>
    /// <param name="conflicts">The files left in conflict, relative to the root.</param>
    /// <param name="ct">Cancels the repair; what is written stays for git to show.</param>
    /// <param name="ofThisStepOnly">Whether a file is of a part this step merges or one merged before; files of the parts
    /// not merged yet are left to their own step, so the two sides of a later merge never carry two repairs of one file.</param>
    /// <param name="held">
    /// The paths <c>.dotskitignore</c> holds, relative to the root: no file of them is repaired, since the upgrade
    /// writes no line of one, a using of a type the template moved among them.
    /// </param>
    /// <param name="notes">Optional sink collecting unrepairable-file notes for this call.</param>
    public async Task<IReadOnlyList<Repair>> BeforeBuildAsync(string root, TypeMap map, IReadOnlyList<string> conflicts, CancellationToken ct,
        Func<string, bool>? ofThisStepOnly = null, IReadOnlySet<string>? held = null, List<string>? notes = null)
    {
        var left = conflicts.Select(c => Path.GetFullPath(Path.Combine(root, c))).ToHashSet(PathComparer);
        List<string> unrepairable = [];
        var files = SourceFiles(root, unrepairable).Where(f => !left.Contains(f.File) && !left.Contains(f.Project) && !HeldFiles.Holds(root, held, f.File));
        if (ofThisStepOnly is not null)
        {
            files = files.Where(f => ofThisStepOnly(Relative(root, f.File)));
        }

        // The files are read here, not lazily: SourceFiles fills what it cannot place as it yields, so a deferred
        // enumeration would leave the notes written before the files were ever looked at.
        var sources = files.ToList();
        notes?.AddRange(unrepairable.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        var repairs = ReferenceRepairs.FromText(sources, map, root);
        return repairs.Count == 0 ? [] : await writer.ApplyAsync(repairs, ct);
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// The C# files under src with their project, the nearest .csproj above them, their usings and the namespaces
    /// they declare. A folder with two projects names no one project, and its files are left to the build.
    /// </summary>
    private static IEnumerable<SourceFile> SourceFiles(string root, List<string> unrepairable)
    {
        var src = Path.Combine(root, Layout.SourceFolder);
        if (!Directory.Exists(src))
        {
            yield break;
        }

        // Through Folders, which never descends into a folder that is a link: a file of another place is not the
        // solution's to repair, and a write there would be outside what git can undo.
        var files = Folders.FilesOf(src).ToList();
        var byFolder = files.Where(p => p.EndsWith(Layout.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => Path.GetDirectoryName(p)!, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var projects = byFolder.Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => Path.GetFullPath(g.Single()), StringComparer.OrdinalIgnoreCase);
        // Two projects in one folder: no file of it says which one it belongs to, so a using or a reference the repair
        // would write has no certain target. The files are named for the report rather than dropped.
        var ambiguous = byFolder.Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => g.Select(p => Path.GetFileName(p) ?? p).Order(StringComparer.Ordinal).ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            if (Path.GetRelativePath(src, file).Replace('\\', '/').Split('/').Any(Layout.Ignored.Contains))
            {
                continue;
            }

            if (ProjectOf(file, projects) is not { } project)
            {
                if (Ambiguous(root, file, ambiguous) is { } why)
                {
                    unrepairable.Add(why);
                }

                continue;
            }

            var text = File.ReadAllText(file);
            yield return new SourceFile(Path.GetFullPath(file), project, UsingLines.Of(text), UsingLines.Declared(text), text);
        }
    }

    /// <summary>
    /// The note for a file whose folder holds two projects, with the path as the team knows it: a temporary tree's
    /// absolute path is not the solution's, and a note that changes with every copy never collapses with its twin.
    /// </summary>
    private static string? Ambiguous(string root, string file, Dictionary<string, List<string>> ambiguous)
    {
        for (var dir = Path.GetDirectoryName(file); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (ambiguous.TryGetValue(dir, out var projects))
            {
                return $"{Relative(root, file)}: its folder holds {string.Join(" and ", projects)}, so no one project names it and its usings are left alone; move the file into one of the projects or name the project by hand.";
            }
        }

        return null;
    }

    private static string? ProjectOf(string file, Dictionary<string, string> projects)
    {
        for (var dir = Path.GetDirectoryName(file); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (projects.TryGetValue(dir, out var project))
            {
                return project;
            }
        }

        return null;
    }
}
