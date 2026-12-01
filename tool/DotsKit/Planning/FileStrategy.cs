namespace DotsKit.Planning;

/// <summary>How a file with a wide blast radius cuts the solution into stages, as the tool encapsulates it for its class (ADR-010).</summary>
internal enum Split
{
    /// <summary>It does not cut: the file merges with the stage its folder gives it, and its order among the files of that stage does not matter.</summary>
    None,

    /// <summary>It acts on every project below it, so its merge changes what every stage sees: it goes in the first stage, before any other.</summary>
    Whole,

    /// <summary>It states the build graph, whose own order - a project before the projects it references - refines the stages of a stage.</summary>
    Graph,
}

/// <summary>
/// What the tool can do about a file a stage could not merge cleanly, by how sure its knowledge is (ADR-010, the three
/// rungs of the ladder).
/// </summary>
internal enum Compensation
{
    /// <summary>Nothing to compensate with: the conflict stays for a person, and the run says what the file reaches.</summary>
    None,

    /// <summary>The tool knows the answer from the two template outputs: it writes the repair itself, with no question.</summary>
    Exact,

    /// <summary>The tool infers the answer and may be wrong: it offers the repair, names the inference and waits for a yes.</summary>
    Heuristic,

    /// <summary>The file is taken whole or not at all: a mismatch stops the run, and no repair is offered.</summary>
    Never,
}

/// <summary>
/// The strategy the tool holds for a class of file with a wide blast radius: how the file cuts the solution into stages
/// and what may be done about it when a stage leaves it broken. 3.0 keeps these in the binary, keyed by the class the
/// registry states - the registry says what a file is, the tool knows what to do about that kind of file.
/// </summary>
/// <param name="Split">How the file cuts the solution into stages.</param>
/// <param name="Compensation">What the tool may do when the file is left broken.</param>
/// <param name="Name">The strategy's name, the word a report and a question address it by.</param>
/// <param name="Offer">What the strategy proposes to do about a break, one sentence for the person it asks.</param>
internal sealed record FileStrategy(Split Split, Compensation Compensation, string Name, string Offer)
{
    /// <summary>
    /// The compensation of a node (ADR-010): the strictest of the strategies of the registry files it holds. An exact
    /// repair outweighs a stub (None or Never); null when the node holds no registry file - an ordinary node, where the
    /// build decides and the inference still runs.
    /// </summary>
    public static Compensation? OfNode(IEnumerable<ProtectedFile> entries)
    {
        Compensation? found = null;
        foreach (var entry in entries)
        {
            var compensation = Of(entry.Class).Compensation;
            found = found is null || (found is Compensation.None or Compensation.Never && compensation is Compensation.Exact)
                ? compensation
                : found;
        }

        return found;
    }

    /// <summary>
    /// The strategy of a class. A class the registry states and the tool has not heard of reaches here as
    /// <see cref="FileClass.Opaque"/>, and gets the cautious reading: no cut of its own, and no repair offered.
    /// </summary>
    public static FileStrategy Of(FileClass @class) => @class switch
    {
        // A build import or a central file of package versions acts on every project below it, and moving a version into
        // the central file is determinable from the two texts; a version that differs is not, and is asked about.
        FileClass.Composable => new(Split.Whole, Compensation.Exact, "central-version",
            "move the version the team's project declares into the central file, and take the template's line"),
        // A solution file states the graph, which orders the projects of a stage; dotnet sln writes it, never a merge.
        FileClass.StructuralAggregator => new(Split.Graph, Compensation.Exact, "solution-graph",
            "write the solution file by the projects the stage lists, dotnet sln does that"),
        // A cascade reaches every file of a folder, but its merge breaks no build: the stages are cut by the projects.
        FileClass.Cascading => new(Split.None, Compensation.None, "person-resolves",
            "leave the conflict to a person: the file breaks no build, the merge cannot settle it alone"),
        // A file of its own: its content merges by line, and a conflict is a person's to settle.
        FileClass.Mergeable => new(Split.None, Compensation.None, "person-resolves",
            "leave the conflict to a person: a line-merged file settles by their own reading"),
        // Taken whole or not at all: no merge, no repair, a stop on the mismatch.
        FileClass.Atomic => new(Split.None, Compensation.Never, "whole-or-stop",
            "stop the run: the file is taken whole or not at all, and no repair of it is offered"),
        // A hub the template never shipped: no cut of its own, and no inference - only the reason it blocks the merge.
        _ => new(Split.None, Compensation.None, "unknown-file",
            "leave the file to a person: the tool has no reading of what it is"),
    };
}
