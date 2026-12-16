namespace DotsKit.Core.Planning;

/// <summary>Blast radius of a file (issue #270 / ADR-010 schemaVersion 2), ordered least to most strict.</summary>
internal enum FileImpact
{
    None = 0,
    Vertical = 1,
    Horizontal = 2,
    Both = 3,
}

/// <summary>Stage ownership of a file (issue #270 / ADR-010 schemaVersion 2), ordered least to most strict.</summary>
internal enum FileStage
{
    Absorbed = 0,
    Anchor = 1,
    Self = 2,
}

/// <summary>Conflict resolution strategy of a file (issue #270 / ADR-010 schemaVersion 2), ordered least to most strict.</summary>
internal enum FileMerge
{
    Auto = 0,
    Structural = 1,
    PreserveUser = 2,
    ManualOnly = 3,
}

/// <summary>
/// Five orthogonal atoms of a file rule (issue #270 / ADR-010 schemaVersion 2).
/// Template rules and team local overrides combine as strictness lattices, atom by atom:
/// the stricter value always wins (commutative, associative, idempotent - proven in spec/planner/verify_planner.py).
/// </summary>
internal readonly record struct FileAtoms(
    FileImpact Impact,
    FileStage Stage,
    FileMerge Merge,
    bool Gate,
    bool AllowForce)
{
    /// <summary>Maps a schemaVersion 1 <see cref="FileClass"/> preset to its equivalent v2 atoms.</summary>
    public static FileAtoms PresetOf(FileClass @class, bool gate, bool allowForce) => @class switch
    {
        FileClass.Composable => new(FileImpact.Both, FileStage.Anchor, FileMerge.PreserveUser, gate, allowForce),
        FileClass.Cascading => new(FileImpact.Vertical, FileStage.Absorbed, FileMerge.PreserveUser, gate, allowForce),
        FileClass.StructuralAggregator => new(FileImpact.Horizontal, FileStage.Anchor, FileMerge.Structural, gate, allowForce),
        FileClass.Mergeable => new(FileImpact.None, FileStage.Absorbed, FileMerge.Auto, gate, allowForce),
        FileClass.Atomic => new(FileImpact.Both, FileStage.Self, FileMerge.ManualOnly, gate, allowForce),
        _ => new(FileImpact.Both, FileStage.Self, FileMerge.ManualOnly, Gate: true, AllowForce: false),
    };

    /// <summary>
    /// Strictness lattice join (ADR-010 / #270): stricter value wins on every atom independently.
    /// Impact is a 2D bitmask lattice (Vertical | Horizontal = Both); Stage and Merge use ordinal max;
    /// Gate: true &gt; false; AllowForce: false &gt; true.
    /// </summary>
    public static FileAtoms Join(FileAtoms a, FileAtoms b) => new(
        Impact: (FileImpact)((int)a.Impact | (int)b.Impact),
        Stage: a.Stage >= b.Stage ? a.Stage : b.Stage,
        Merge: a.Merge >= b.Merge ? a.Merge : b.Merge,
        Gate: a.Gate || b.Gate,
        AllowForce: a.AllowForce && b.AllowForce);

    public static FileImpact? ParseImpact(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "none" => FileImpact.None,
        "vertical" => FileImpact.Vertical,
        "horizontal" => FileImpact.Horizontal,
        "both" => FileImpact.Both,
        _ => null,
    };

    public static FileStage? ParseStage(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "absorbed" => FileStage.Absorbed,
        "anchor" => FileStage.Anchor,
        "self" => FileStage.Self,
        _ => null,
    };

    public static FileMerge? ParseMerge(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "auto" => FileMerge.Auto,
        "structural" => FileMerge.Structural,
        "preserve-user" => FileMerge.PreserveUser,
        "manual-only" => FileMerge.ManualOnly,
        _ => null,
    };
}
