using System.Text.Json;
using DotsKit.Ignoring;

namespace DotsKit.Core.Planning;

/// <summary>The kind of influence a file has over the files around it, as the registry of ADR-010 names it.</summary>
internal enum FileClass
{
    /// <summary>The build imports it by mask, as Directory.Build.props: the rules can stand in a file of their own, imported by a condition.</summary>
    Composable,

    /// <summary>It reaches down into every file of the folder, as .editorconfig and .gitignore: the rules can stand in the subfolders.</summary>
    Cascading,

    /// <summary>It states the shape of the whole tree, as All.sln and version.json: a structural command writes it, never a merge.</summary>
    StructuralAggregator,

    /// <summary>A file of its own whose content a team and the template both own, as a workflow or a compose file.</summary>
    Mergeable,

    /// <summary>A contract taken whole or not at all, as global.json: it is not merged and not repaired.</summary>
    Atomic,

    /// <summary>What the tool knows nothing about, a class of a newer template among them: it blocks --force and pauses on a red gate.</summary>
    Opaque,
}

/// <summary>
/// One entry of the registry: what the tool knows about a file with a wide blast radius. It says nothing about stages;
/// the engine derives those (ADR-010).
/// A property the file leaves out is no statement, not a negative one: the cautious reading is what the absence of a
/// statement must give everywhere, so a missing <see cref="Gate"/> asks for the check and a missing
/// <see cref="AllowForce"/> keeps the file out of --force's reach. The two say which of them the file stated, so a
/// team's entry that answers one atom leaves the rest as the template stated them (ADR-010: the stricter value wins on
/// each atom separately).
/// </summary>
/// <param name="Pattern">A path or a gitignore-style mask, matched from the solution's root.</param>
/// <param name="Class">The kind of influence the file has; a class the tool does not know is <see cref="FileClass.Opaque"/>.</param>
/// <param name="Gate">Whether the stage that touches the file ends with a check that must pass before the next stage.</param>
/// <param name="AllowForce">Whether --force may take this file whole on the template's side.</param>
/// <param name="Rationale">Why the file is on the list, in one sentence, for the report and for a person reading a diff.</param>
/// <param name="StatesGate">Whether the entry states <paramref name="Gate"/>; false when the file leaves it out.</param>
/// <param name="StatesAllowForce">Whether the entry states <paramref name="AllowForce"/>; false when the file leaves it out.</param>
/// <param name="StatesClass">Whether the entry states <paramref name="Class"/>; false when the file leaves it out.</param>
/// <param name="StatesRationale">Whether the entry states <paramref name="Rationale"/>; false when the file leaves it out.</param>
/// <param name="StatedImpact">Explicit v2 impact atom when stated in JSON; null when omitted.</param>
/// <param name="StatedStage">Explicit v2 stage atom when stated in JSON; null when omitted.</param>
/// <param name="StatedMerge">Explicit v2 merge atom when stated in JSON; null when omitted.</param>
internal sealed record ProtectedFile(string Pattern, FileClass Class, bool Gate, bool AllowForce, string Rationale,
    bool StatesGate = true, bool StatesAllowForce = true, bool StatesClass = true, bool StatesRationale = true,
    FileImpact? StatedImpact = null, FileStage? StatedStage = null, FileMerge? StatedMerge = null)
{
    /// <summary>Effective v2 atoms for this rule (stated atoms override the v1 class preset).</summary>
    public FileAtoms Atoms
    {
        get
        {
            var preset = FileAtoms.PresetOf(Class, Gate, AllowForce);
            return new FileAtoms(
                Impact: StatedImpact ?? preset.Impact,
                Stage: StatedStage ?? preset.Stage,
                Merge: StatedMerge ?? preset.Merge,
                Gate: Gate,
                AllowForce: AllowForce);
        }
    }

    /// <summary>The class an entry names; a name the tool has not heard of, and no name at all, is opaque.</summary>
    public static FileClass ClassOf(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "composable" => FileClass.Composable,
        "cascading" => FileClass.Cascading,
        "structural-aggregator" => FileClass.StructuralAggregator,
        "mergeable" => FileClass.Mergeable,
        "atomic" => FileClass.Atomic,
        _ => FileClass.Opaque,
    };
}

/// <summary>
/// The files with a wide blast radius, as the registry of ADR-010 states them: the template's
/// <c>.dotskit/protected-files.json</c> and the team's <c>.dotskit/protected-files.local.json</c>, read together. The
/// schema is open: a property the tool does not know is ignored, and a class it does not know degrades to
/// <see cref="FileClass.Opaque"/> rather than stopping the run. A newer template may add metadata a 3.0 tool ignores;
/// a tool that refused what it did not know could not read a template that adds a field.
/// A path matching no entry is an ordinary file: the registry covers what the template ships, and the template's CI is
/// what catches a new wide-blast file before a team meets it unregistered.
/// </summary>
/// <param name="Files">The template's entries in the order it lists them, the team's after them.</param>
/// <param name="SchemaVersion">The version of the schema the template's file states; 1 when it states none.</param>
internal sealed record ProtectedRegistry(IReadOnlyList<ProtectedFile> Files, int SchemaVersion)
{
    public static readonly ProtectedRegistry Empty = new([], 1);

    /// <summary>
    /// The registry of a solution: the template's facts, read from the output the upgrade goes to, and the team's, read
    /// from the solution. <c>.dotskit</c> is no part of a merge - the tool never writes it - so the template's file is
    /// read where the template writes it, and the registry the tool holds is always the one of the version it installs.
    /// </summary>
    /// <param name="solutionRoot">The solution's root, where the team's own file sits.</param>
    /// <param name="templateTree">The template's output whose registry is read; null when there is none, as for a new solution.</param>
    public static ProtectedRegistry Load(string solutionRoot, string? templateTree)
    {
        var template = templateTree is null ? Empty : Read(templateTree, Layout.ProtectedFilesPath);
        var local = Read(solutionRoot, Layout.ProtectedFilesLocalPath);
        return new(Overlaid(template.Files, local.Files), template.SchemaVersion);
    }

    /// <summary>
    /// The template's entries with the team's over them: an entry the team's file names under a pattern the template's
    /// has replaces it where it stands, so the list holds a pattern once; an entry for a pattern of the team's own goes
    /// after them all. Which entry answers a path is git's to decide on the merged list, so a team's mask that shadows
    /// the template's without naming the same pattern wins as a later line, as it would in <c>.dotskitignore</c>.
    /// </summary>
    private static List<ProtectedFile> Overlaid(IReadOnlyList<ProtectedFile> template, IReadOnlyList<ProtectedFile> local)
    {
        var entries = new List<ProtectedFile>(template);
        foreach (var entry in local)
        {
            var at = entries.FindIndex(e => string.Equals(e.Pattern, entry.Pattern, StringComparison.Ordinal));
            if (at < 0)
            {
                entries.Add(entry);
            }
            else
            {
                entries[at] = Stricter(entries[at], entry);
            }
        }

        return entries;
    }

    /// <summary>
    /// One pattern as the template states it and as the team states it, by the atom (ADR-010): the team's word on an atom
    /// it states wins, and an atom it leaves out stays the template's. An entry replaces the whole record otherwise, and
    /// a team answering "may --force take this file" would silently drop the class and turn the check off by not
    /// repeating the gate.
    /// </summary>
    private static ProtectedFile Stricter(ProtectedFile template, ProtectedFile local)
    {
        var baseAtoms = template.Atoms;
        var hasAtomOverride = local.StatesClass || local.StatedImpact is not null || local.StatedStage is not null || local.StatedMerge is not null;
        var localBase = local.StatesClass ? FileAtoms.PresetOf(local.Class, local.Gate, local.AllowForce) : baseAtoms;
        var localEffective = new FileAtoms(
            Impact: local.StatedImpact ?? localBase.Impact,
            Stage: local.StatedStage ?? localBase.Stage,
            Merge: local.StatedMerge ?? localBase.Merge,
            Gate: local.StatesGate ? local.Gate : baseAtoms.Gate,
            AllowForce: local.StatesAllowForce ? local.AllowForce : baseAtoms.AllowForce);
        var joined = FileAtoms.Join(baseAtoms, localEffective);

        return template with
        {
            Class = local.StatesClass ? local.Class : template.Class,
            Rationale = local.StatesRationale ? local.Rationale : template.Rationale,
            Gate = local.StatesGate ? local.Gate : template.Gate,
            AllowForce = local.StatesAllowForce ? local.AllowForce : template.AllowForce,
            StatesClass = true,
            StatesRationale = true,
            StatesGate = true,
            StatesAllowForce = true,
            StatedImpact = hasAtomOverride ? joined.Impact : template.StatedImpact,
            StatedStage = hasAtomOverride ? joined.Stage : template.StatedStage,
            StatedMerge = hasAtomOverride ? joined.Merge : template.StatedMerge,
        };
    }

    /// <summary>
    /// The entries that match the paths, the team's over the template's: the patterns go to git as one list, the
    /// template's first, and git's own rule - a later line over the ones above it - makes an entry of the team's win
    /// where both name a path. git also reads the masks, so a path and a mask mean what they mean in
    /// <c>.dotskitignore</c>.
    /// </summary>
    /// <param name="root">The solution's root the paths are relative to.</param>
    /// <param name="patterns">The matcher, git in production.</param>
    /// <param name="paths">The paths to look up, relative to the root with forward slashes.</param>
    /// <param name="ct">Cancels the match.</param>
    public async Task<IReadOnlyDictionary<string, ProtectedFile>> MatchAsync(string root, IGitPatterns patterns,
        IReadOnlyList<string> paths, CancellationToken ct)
    {
        if (Files.Count == 0 || paths.Count == 0)
        {
            return new Dictionary<string, ProtectedFile>(StringComparer.Ordinal);
        }

        var lines = Files.Select(f => f.Pattern).ToList();
        var matches = await patterns.MatchAsync(root, [new PatternFile("", lines)], paths, ct);
        var found = new Dictionary<string, ProtectedFile>(StringComparer.Ordinal);
        foreach (var match in matches)
        {
            // Negated gitignore patterns (!pattern) cancel an earlier match and unprotect the path.
            if (match.Pattern.StartsWith('!'))
            {
                continue;
            }

            // A pattern answers for the entry on its line; a line of no entry is none - the matcher adds none of its own.
            if (match.Line >= 1 && match.Line <= Files.Count)
            {
                found[match.Path] = Files[match.Line - 1];
            }
        }

        return found;
    }

    /// <summary>
    /// A registry file of one tree, relative to its root; a tree without the file has no entries. The entries keep the
    /// order of the file and one entry per line, since the line is how a match finds its entry: an entry with no pattern
    /// is refused rather than dropped, which would move every entry below it onto the wrong line.
    /// </summary>
    private static ProtectedRegistry Read(string root, string relative)
    {
        var path = Path.Combine(root, relative);
        if (!File.Exists(path))
        {
            return Empty;
        }

        Document? document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), Json);
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException($"{relative} is not the JSON this version reads ({e.Message}): fix the file, or put it back from git.");
        }

        var entries = new List<ProtectedFile>();
        var lines = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in document?.Files ?? [])
        {
            if (entry?.Pattern is not { Length: > 0 } pattern)
            {
                throw new InvalidOperationException(
                    $"{relative} has an entry with no pattern at position {entries.Count + 1}: give it a pattern, or take the entry out. Nothing is written.");
            }

            // Which of two entries for one pattern answers a path would be decided by their order alone, so a file that
            // names a pattern twice is refused rather than read as whichever line came last.
            var name = pattern.Trim();
            if (lines.TryGetValue(name, out var first))
            {
                throw new InvalidOperationException(
                    $"{relative} names {name} twice, at position {first + 1} and {entries.Count + 1}: one entry per pattern, since which of them answers a path would be the order's to decide. Nothing is written.");
            }

            lines[name] = entries.Count;

            // An atom the file leaves out is no statement: the cautious reading is what the absence must give, and the
            // flags say the file stated nothing so a team's entry keeps the template's word on that atom.
            var @class = ProtectedFile.ClassOf(entry.Class);
            var gate = entry.Gate ?? true;
            var allowForce = entry.AllowForce ?? false;
            var statedImpact = FileAtoms.ParseImpact(StringOrNull(entry.Impact));
            var statedStage = FileAtoms.ParseStage(StringOrNull(entry.Stage));
            var statedMerge = FileAtoms.ParseMerge(StringOrNull(entry.Merge));

            entries.Add(new ProtectedFile(pattern.Trim(), @class,
                Gate: gate, AllowForce: allowForce, Rationale: entry.Rationale ?? "",
                StatesGate: entry.Gate is not null, StatesAllowForce: entry.AllowForce is not null,
                StatesClass: entry.Class is not null, StatesRationale: entry.Rationale is not null,
                StatedImpact: statedImpact, StatedStage: statedStage, StatedMerge: statedMerge));
        }

        return new(entries, document?.SchemaVersion ?? 1);
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>The file as written: the properties the tool knows are read and the rest is skipped, as the schema asks.</summary>
    private sealed class Document
    {
        public int? SchemaVersion { get; init; }

        public List<Entry?>? Files { get; init; }

        internal sealed class Entry
        {
            public string? Pattern { get; init; }

            public string? Class { get; init; }

            public bool? Gate { get; init; }

            public bool? AllowForce { get; init; }

            public string? Rationale { get; init; }

            // Open schema (ADR-010): read as JsonElement so unknown non-string values are ignored instead of failing deserialization.
            public JsonElement? Impact { get; init; }

            public JsonElement? Stage { get; init; }

            public JsonElement? Merge { get; init; }
        }
    }

    private static string? StringOrNull(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
}
