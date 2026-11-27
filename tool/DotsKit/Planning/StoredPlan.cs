using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotsKit.Io;

namespace DotsKit.Planning;

/// <summary>
/// The plan of an upgrade, written once beside the manifest when the upgrade begins and read by every later run
/// instead of deriving again (ADR-010): a file that appears later, a registry that changes or a tree a person
/// edited between nodes cannot move a path to another node or change the order. The file belongs to the upgrade in
/// progress: the last node moves the manifest to the release and removes it.
/// </summary>
internal sealed record StoredPlan
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The version of the file's shape; a reader that does not know it refuses the file rather than guessing.</summary>
    public const int Schema = 1;

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_schemaVersion")]
    public string SchemaComment => "The shape of this file; a dotskit that does not know it refuses the file rather than guessing";

    public int SchemaVersion { get; init; } = Schema;

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_to")]
    public string ToComment => "The release the upgrade goes to; the plan is read only by a run of the same upgrade";

    /// <summary>The release the upgrade goes to, as the manifest's upgrade names it.</summary>
    public required string To { get; init; }

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_nodes")]
    public string NodesComment => "The nodes of the upgrade in the order they merge: a node holds its own paths, its gate and its children";

    /// <summary>The nodes in the order they merge; a node with no paths of its own holds children only.</summary>
    public required List<StoredNode> Nodes { get; init; }

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_branch")]
    public string BranchComment => "The branch this plan was derived on; a run of another branch never reads it - the file name carries the same branch";

    /// <summary>The branch the plan was derived on: the file name carries it as the address, this field as the signature.</summary>
    public string? Branch { get; init; }

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_state")]
    public string StateComment => "Where the run stands: Merging, Adapting, Checking, Committed, Advising, PausedOnGate or Conflicted - one state, never two";

    /// <summary>
    /// Where the run of the upgrade stands (ADR-010): one state, so a pause and a conflict can never both be written.
    /// A run that began before the state existed reads it from the manifest's flags, and the state is written from then on.
    /// </summary>
    public RunState State { get; init; } = RunState.Merging;

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_node")]
    public string NodeComment => "The node the state is of: the one merging, paused or in conflict; null before the first node and after the last";

    /// <summary>The node the state is of: the one merging, paused or in conflict; null before the first and after the last.</summary>
    public string? Node { get; init; }

    /// <summary>The plan of the nodes as the engine holds them, for the release the upgrade goes to.</summary>
    public static StoredPlan Of(IReadOnlyList<PlanNode> nodes, string to) =>
        new() { To = to, Nodes = [.. nodes.Select(StoredNode.Of)] };

    /// <summary>
    /// The plan of a run that stopped before the state existed: the state comes from the manifest's flags - a paused gate
    /// is <see cref="RunState.PausedOnGate"/>, a set in conflict is <see cref="RunState.Conflicted"/>, anything else is
    /// <see cref="RunState.Merging"/> - and the flags were written only while a run stood still. A plan of another release
    /// is no plan of this upgrade, and a run derives its own.
    /// </summary>
    public static StoredPlan Migrated(IReadOnlyList<PlanNode> nodes, string to, string? pausedOnGate, string? inConflict) =>
        new()
        {
            To = to,
            Nodes = [.. nodes.Select(StoredNode.Of)],
            State = pausedOnGate is not null ? RunState.PausedOnGate : inConflict is not null ? RunState.Conflicted : RunState.Merging,
            Node = pausedOnGate,
        };

    /// <summary>Writes the state this run reached, with the node it is of, beside the plan.</summary>
    public StoredPlan At(RunState state, string? node) =>
        this with { State = state, Node = node };

    /// <summary>
    /// The plan moved to <paramref name="state"/>, refused unless the diagram allows the step (ADR-010): the state of a run
    /// decides what it may do next, so a transition is refused by name rather than written and read back as if it happened.
    /// </summary>
    public StoredPlan At(RunState state, string? node, bool mayEnterFromOutside) =>
        RunStateDiagram.Allows(State, state, mayEnterFromOutside, this, node)
            ? this with { State = state, Node = node }
            : throw new InvalidOperationException(
                $"The run stands in {State}{(Node is { } here ? $" on {here}" : "")} and cannot go to {state}: "
                + $"from here it goes to {string.Join(", ", RunStateDiagram.NextOf(State, mayEnterFromOutside))}, and {RunState.PausedOnGate} and {RunState.Conflicted} leave the machine - only --continue enters it again.");

    /// <summary>The plan with a state that keeps the node the journal holds, for a step that speaks of no node of its own.</summary>
    public StoredPlan At(RunState state, bool mayEnterFromOutside) => At(state, Node, mayEnterFromOutside);

    /// <summary>The file's text as a plan: a file that does not read - a state this tool does not know, a field of a wrong shape - is refused naming the file, not with the reader's own message.</summary>
    private static StoredPlan? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<StoredPlan>(File.ReadAllText(path), Json);
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException($"{path} does not read: {e.Message} Run dotskit upgrade again to derive the plan afresh.", e);
        }
    }

    /// <summary>The nodes back as the engine holds them.</summary>
    public IReadOnlyList<PlanNode> ToNodes() => [.. Nodes.Select(n => n.ToNode())];

    /// <summary>
    /// The plan's file of a solution, in the solution itself (ADR-010): <c>.dotskit/plans/&lt;branch&gt;.json</c>, the
    /// branch slugged for the file name with four hex of its hash against a slug collision, so every branch of the
    /// solution keeps its own plan and a copy of the repository carries them. Null when HEAD is detached: a plan
    /// belongs to a branch, and a run with none derives its plan on every start.
    /// </summary>
    internal static string? PlanPathOf(string root)
    {
        if (BranchOf(root) is not { } branch)
        {
            return null;
        }

        var slug = string.Concat(branch.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '-'));
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(branch)))[..4].ToLowerInvariant();
        return Path.Combine(root, Layout.PlansFolder.Replace('/', Path.DirectorySeparatorChar), $"{slug}.{hash}.json");
    }

    /// <summary>The branch HEAD names, read from .git/HEAD; null when detached or no repository. A worktree's .git is a file naming its gitdir.</summary>
    internal static string? BranchOf(string root)
    {
        var dotGit = Path.Combine(root, ".git");
        try
        {
            if (File.Exists(dotGit) && File.ReadAllText(dotGit) is { } pointer && pointer.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                dotGit = Path.GetFullPath(Path.Combine(root, pointer["gitdir:".Length..].Trim()));
            }

            var head = Path.Combine(dotGit, "HEAD");
            return File.Exists(head) && File.ReadAllText(head).Trim() is { } text && text.StartsWith("ref: refs/heads/", StringComparison.Ordinal)
                ? text["ref: refs/heads/".Length..]
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The plan's folder is kept out of the tree by the repository's own exclude file: it is not committed, it works
    /// in a solution updated from 2.x whose .gitignore has no rule for it, and the merge of the tree stays clean.
    /// </summary>
    private static void EnsureExcluded(string root)
    {
        try
        {
            var dotGit = Path.Combine(root, ".git");
            if (File.Exists(dotGit) && File.ReadAllText(dotGit) is { } pointer && pointer.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                dotGit = Path.GetFullPath(Path.Combine(root, pointer["gitdir:".Length..].Trim()));
                // A worktree's gitdir is its own, under the main repository's .git/worktrees/<name>: git reads the
                // exclude of the repository it shares, named by the commondir file beside that gitdir, never the one
                // inside the worktree's own folder. Writing there would leave the plan in the tree for all to see.
                var common = Path.Combine(dotGit, "commondir");
                if (File.Exists(common) && File.ReadAllText(common).Trim() is { Length: > 0 } until)
                {
                    dotGit = Path.GetFullPath(Path.Combine(dotGit, until));
                }
            }

            var info = Path.Combine(dotGit, "info");
            var exclude = Path.Combine(info, "exclude");
            const string rule = Layout.PlansFolder + "/";
            if (!Directory.Exists(dotGit))
            {
                return;
            }

            if (!File.Exists(exclude) || !File.ReadAllLines(exclude).Contains(rule, StringComparer.Ordinal))
            {
                Directory.CreateDirectory(info);
                var startsLine = !File.Exists(exclude) || new FileInfo(exclude).Length == 0;
                File.AppendAllText(exclude, (startsLine ? "" : "\n") + rule + "\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The plan the file of the solution holds; null when there is none - no upgrade begun, or it finished.</summary>
    public static StoredPlan? Load(string root)
    {
        if (PlanPathOf(root) is not { } path || !File.Exists(path))
        {
            return null;
        }

        var plan = Read(path);
        // The signature against the address: a file whose branch is not the one HEAD names is no plan of this run -
        // it is ignored the way a file of another branch is, never read as this branch's own.
        if (plan is { Branch: { } signed } && BranchOf(root) is { } current && signed != current)
        {
            return null;
        }

        return plan switch
        {
            null => throw new InvalidOperationException($"{path} is empty: remove it and run dotskit upgrade to derive the plan again."),
            { To: null } => throw new InvalidOperationException($"{path} names no release: remove it and run dotskit upgrade to derive the plan again."),
            { Nodes: null } => throw new InvalidOperationException($"{path} has no nodes: remove it and run dotskit upgrade to derive the plan again."),
            { SchemaVersion: not Schema } => throw new InvalidOperationException($"{path} is of shape {plan.SchemaVersion}, and this dotskit reads shape {Schema}: update the tool, or remove the file and run dotskit upgrade to derive the plan again."),
            _ => plan,
        };
    }

    /// <summary>Writes the plan whole, so a run stopped in the middle never leaves half a plan; its folder comes with it on a first run.</summary>
    public void Write(string root)
    {
        if (PlanPathOf(root) is not { } path)
        {
            return;
        }

        EnsureExcluded(root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Folders.WriteWhole(path, System.Text.Encoding.UTF8.GetBytes((this with { Branch = BranchOf(root) }).Serialize()));
    }

    /// <summary>The plan as text, with LF line endings on every OS.</summary>
    public string Serialize() => JsonSerializer.Serialize(this, Json).ReplaceLineEndings("\n") + "\n";

    /// <summary>The plan's file is the upgrade's own: it goes when the upgrade finishes.</summary>
    public static void Remove(string root)
    {
        if (PlanPathOf(root) is { } path && File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

/// <summary>A node of the stored plan: a name, the paths of its own, its gate and its children (ADR-010).</summary>
internal sealed record StoredNode(string Name, List<string> Paths, bool Gate, List<StoredNode> Children)
{
    public static StoredNode Of(PlanNode node) =>
        new(node.Name, [.. node.Paths], node.Gate, [.. node.Children.Select(Of)]);

    public PlanNode ToNode() => new(Name, Paths, Children.Select(c => c.ToNode()).ToList()) { Gate = Gate };
}

/// <summary>
/// Where a run of an upgrade stands (ADR-010): one state at a time, written in the plan beside the manifest. A red check
/// and a conflict cannot both be written, as they could when each was a flag of its own, and a transition is refused
/// unless the diagram allows it.
/// </summary>
[JsonConverter(typeof(RunStateJson))]
internal enum RunState
{
    /// <summary>The node's files are merged.</summary>
    Merging,

    /// <summary>The node's merge is adapted to the release: the code it brings builds.</summary>
    Adapting,

    /// <summary>The node's check runs; green commits the node, red goes to a compensation.</summary>
    Checking,

    /// <summary>The node is merged, adapted and checked: it is committed and the next node starts.</summary>
    Committed,

    /// <summary>Reserved: the inferred repairs run inside the check, so the journal never holds this state (ADR-010).</summary>
    CompensatingInferred,

    /// <summary>Neither knowledge nor inference covers the red check: a known advice is printed and the run stops.</summary>
    Advising,

    /// <summary>The check was red and the tree keeps what was written: a person fixes it, then <c>--continue</c> re-checks.</summary>
    PausedOnGate,

    /// <summary>The merge of the node stopped at conflicts: a person resolves them, then <c>--continue</c> adapts the node.</summary>
    Conflicted,
}

/// <summary>
/// The diagram of a run's states (ADR-010): what a state may go to. <see cref="RunState.PausedOnGate"/> and
/// <see cref="RunState.Conflicted"/> leave the machine and are re-entered only through <c>--continue</c>; every other
/// step is the machine's own.
/// </summary>
internal static class RunStateDiagram
{
    /// <summary>The states a state may go to from inside the machine, before the node's check and after it.</summary>
    private static readonly Dictionary<RunState, RunState[]> Inside = new()
    {
        [RunState.Merging] = [RunState.Adapting],
        [RunState.Adapting] = [RunState.Checking],
        // What neither knowledge nor inference covers ends in the advice: a pause is reached from the advice alone, so
        // the hint is never skipped on the way to stopping for a person. The inferred repairs run inside the check, so
        // the journal never holds a state for one: CompensatingInferred is reserved in the type and enters no transition.
        [RunState.Checking] = [RunState.Committed, RunState.Advising],
        [RunState.CompensatingInferred] = [],
        [RunState.Advising] = [RunState.PausedOnGate],
        [RunState.Committed] = [RunState.Merging],
        // The two leave the machine: a merge that stopped at conflicts, and a check that failed for a person.
        [RunState.PausedOnGate] = [],
        [RunState.Conflicted] = [],
    };

    /// <summary>Whether the step from one state to another is the diagram's, by whether the run comes back through --continue.</summary>
    public static bool Allows(RunState from, RunState to, bool fromOutside, StoredPlan plan, string? node) =>
        // A conflict is no state of the machine: any state of the run may stop at one, since a merge stops where it
        // stops and the run is not consulted. What the ADR forbids is a run paused and in conflict at once - so a
        // pause is the one state a conflict is never reached from.
        (to == RunState.Conflicted && from is not RunState.PausedOnGate)
        // A node begins with its merge: the run gives way from wherever the node before it ended to Merging of the next.
        || (fromOutside && to == RunState.Merging && plan.Node is null)
        || (fromOutside && Entering(from, to, plan, node))
        || NextOf(from, fromOutside).Contains(to);

    /// <summary>The states <paramref name="state"/> may go to from here.</summary>
    public static IReadOnlyList<RunState> NextOf(RunState state, bool fromOutside) =>
        fromOutside
            ? state switch
            {
                // --continue after conflicts adapts the node that was left; after a pause it checks it again.
                RunState.Conflicted => [RunState.Adapting],
                // --continue after a pause checks the node again: the person fixed the build, and the check decides what follows.
                RunState.PausedOnGate => [RunState.Checking],
                _ => Inside[state],
            }
            : Inside[state];

    /// <summary>Whether a run entering through --continue goes from the state it was left in to the one it takes.</summary>
    private static bool Entering(RunState from, RunState to, StoredPlan plan, string? node) =>
        from is RunState.Conflicted or RunState.PausedOnGate
        && NextOf(from, fromOutside: true).Contains(to)
        // A caller that names no node is speaking of the one the journal holds: the write that follows keeps it.
        && (plan.Node is null || node is null || plan.Node == node);

}

/// <summary>The state of a run as its name, so the file reads by a person and never by a number that a reorder would move.</summary>
internal sealed class RunStateJson : JsonConverter<RunState>
{
    public override RunState Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.GetString() is { } name && Enum.TryParse<RunState>(name, ignoreCase: true, out var state)
            ? state
            : throw new JsonException($"\"{reader.GetString()}\" is no state of a run: one of {string.Join(", ", Enum.GetNames<RunState>())}.");

    public override void Write(Utf8JsonWriter writer, RunState value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
