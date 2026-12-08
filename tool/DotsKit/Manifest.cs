using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotsKit.PackageUpdates;

namespace DotsKit;

/// <summary>
/// What a solution was generated from: the version of the template, the arguments of the solution - the
/// names, the database, the deployment and the flags Common and the root were generated with - and each
/// service with its own arguments. Kept in <c>.dotskit/manifest.json</c> and committed: it is how the tool
/// rebuilds what the template gave, the base of every merge. Which command made the solution is not kept:
/// a solution is its parts, whatever order they came in.
/// </summary>
internal sealed record Manifest
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // Each field is explained in place by a _comment_<field> key, the notation of the template's appsettings.json:
    // written on every write, skipped on reading, since they have no setter.

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_template")]
    public string TemplateComment => "The version of DotNetSolutionKit the solution is generated with; dotskit upgrade moves it to the tool's";

    public required string Template { get; init; }

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_solution")]
    public string SolutionComment => "The template's arguments of Common and the root: the names, the database, the deployment, the flags the services share";

    /// <summary>The arguments Common and the root files are generated with, without a service's name.</summary>
    public required List<string> Solution { get; init; }

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_services")]
    public string ServicesComment => "Each service by its own arguments; dotskit new adds one or joins flags to one";

    /// <summary>Each service by its arguments, its name (-S) among them.</summary>
    public required List<List<string>> Services { get; init; }

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_packages")]
    public string PackagesComment => "How much of the template's package versions an upgrade brings";

    /// <summary>How much of the template's package versions the solution takes; the template's default when the manifest has none.</summary>
    public PackagePolicy Packages { get; init; } = new();

    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    [JsonPropertyName("_comment_cooldownHours")]
    public string CooldownComment => "The hours a release of the template waits before this solution takes it; at least the tool's own 48, and a higher value here is the team's choice";

    /// <summary>ADR-011: the cooldown this solution holds a release for; null takes the tool's own, and a value below it is raised to the tool's.</summary>
    public int? CooldownHours { get; init; }

    [JsonPropertyName("_comment_upgrade")]
    public string? UpgradeComment => Upgrade is null ? null : "An upgrade made a part at a time (dotskit upgrade, unless --all-at-once): the release it goes to and the parts merged so far; the next dotskit upgrade takes the next part, and the last one moves template to that release";

    public UpgradeInProgress? Upgrade { get; init; }

    public static Manifest? Load(string root)
    {
        var path = Path.Combine(root, Layout.ManifestPath);
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
    }

    /// <summary>The cooldown a solution's manifest states (ADR-011), or null when there is no manifest or it states none.</summary>
    public static int? ReadCooldown(string? root) =>
        root is null ? null : Load(root) is { CooldownHours: { } hours } ? hours : null;

    /// <summary>A manifest from its text, refused with the reason when the solution could not be rebuilt from it.</summary>
    public static Manifest Parse(string text)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(text, Json);
        var problem = manifest switch
        {
            null => "is empty",
            // required only asks the field to be there: a null passes it and would throw where the value is read.
            { Services: null } => "has services set to null",
            { Solution: null } => "has solution set to null",
            { Template: null } => "has template set to null",
            { Services.Count: 0 } => "lists no service",
            _ when manifest.Services.Any(s => s is null) => "has a service set to null",
            _ when !Generation.TemplateVersions.IsVersion(manifest.Template) => $"has no version of the template, but \"{manifest.Template}\"",
            _ when manifest.Services.Any(s => !TemplateArgs.Parse(s).HasService) => "has a service with no -S",
            _ when manifest.Packages is null => "has packages set to null",
            _ when manifest.Packages.Problem is { } packages => packages,
            { Upgrade: { } upgrade } => upgrade.Problem,
            _ => null,
        };
        return problem is null ? manifest! : throw new InvalidOperationException($"{Layout.ManifestPath} {problem}: put it back from git.");
    }

    /// <summary>The manifest as text, with LF line endings on every OS, so a team on two OSes writes the same file.</summary>
    public string Serialize() => JsonSerializer.Serialize(this, Json).ReplaceLineEndings("\n") + "\n";

    [JsonIgnore]
    public TemplateArgs SolutionArgs => TemplateArgs.Parse(Solution);

    [JsonIgnore]
    public IReadOnlyList<TemplateArgs> ServiceArgs => [.. Services.Select(TemplateArgs.Parse)];

    public TemplateArgs? FindService(string name) => ServiceArgs.FirstOrDefault(s => IsNamed(s, name));

    private static bool IsNamed(TemplateArgs service, string name) =>
        string.Equals(service.Service, name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The manifest with a service added, or with the flags of a service it has joined to its own. The solution
    /// takes what the service brings that lives outside a service folder (<see cref="TemplateArgs.WidenBy"/>).
    /// </summary>
    public Manifest WithService(TemplateArgs service)
    {
        var existing = FindService(service.Service);
        // A service keeps the name it has: -S orders is Orders.
        var merged = existing is null ? service : existing.JoinedWith(service).With(TemplateArgs.ServiceName, existing.Service);
        var services = (existing is null ? ServiceArgs.Append(merged) : ServiceArgs.Select(s => IsNamed(s, service.Service) ? merged : s))
            // A flag of the solution's root asks for a file in the root, which a service folder has no place for: the
            // solution carries it (WidenBy below reads the command as given), the service does not.
            .Select(s => s.Without(TemplateArgs.SolutionFile)).ToList();

        return this with
        {
            Solution = SolutionArgs.WidenBy(merged).InTemplateOrder().ToArgs(),
            Services = [.. services.Select(s => s.ToArgs())],
        };
    }

    /// <summary>
    /// The manifest with a service added and the solution left as it is: a service the template alone generated
    /// changed nothing outside its folder, so the base it was generated from has the solution unwidened.
    /// </summary>
    public Manifest WithServiceAsItIs(TemplateArgs service) => WithService(service) with { Solution = Solution };

    public Manifest WithTemplate(string version) => this with { Template = version };

    /// <summary>The manifest with the values in the form of <paramref name="to"/>: the Messaging value names the transport since 3.0.</summary>
    public Manifest InWordsOf(string to) =>
        this with { Solution = ValuesOf(SolutionArgs, to), Services = [.. ServiceArgs.Select(service => ValuesOf(service, to))] };

    /// <summary>
    /// The manifest with the solution's arguments widened by every service: the flags the services share, since a
    /// capability a service uses lives outside its folder and must be generated with the solution. The base of an
    /// upgrade keeps the manifest as it was, so only the target is widened.
    /// </summary>
    public Manifest Widened() =>
        this with
        {
            Solution = ServiceArgs.Aggregate(SolutionArgs, (solution, service) => solution.WidenBy(service)).InTemplateOrder().ToArgs(),
        };

    /// <summary>
    /// The upgrade a part at a time this solution is in, with <paramref name="part"/> merged; the last part ends it.
    /// <paramref name="parts"/> are the parts of the upgrade in their order, kept from its first run. The last part
    /// moves the template to <paramref name="to"/> and the values to the form of <paramref name="to"/>: the tool
    /// writes the rename, so the team never edits the manifest for one.
    /// </summary>
    public Manifest WithPartMerged(string to, string part, bool last, IReadOnlyList<string> parts) =>
        last
            ? this with { Template = to, Upgrade = null, Solution = ValuesOf(SolutionArgs, to), Services = [.. ServiceArgs.Select(service => ValuesOf(service, to))] }
            : this with { Upgrade = new UpgradeInProgress { To = to, Parts = [.. parts], Done = [.. (Upgrade?.Done ?? []).Append(part).Distinct(StringComparer.Ordinal)] } };

    /// <summary>The arguments with the Messaging value in the form of <paramref name="to"/>; the arguments as they are when they name no Messaging.</summary>
    private static List<string> ValuesOf(TemplateArgs args, string to) =>
        args["Messaging"] is { } messaging
            ? args.With("Messaging", Generation.TemplateVersions.TransportValueFor(to, messaging)).ToArgs()
            : args.ToArgs();

    /// <summary>
    /// The manifest with the files the merge of the current part left in conflict: the stopping run writes the set, and
    /// the run after the resolution reads it back to say what is left of it (ADR-010).
    /// </summary>
    /// <param name="conflicts">The paths the merge left unmerged, relative to the root.</param>
    public Manifest WithConflicts(IReadOnlyList<string> conflicts) =>
        Upgrade is { } upgrade
            ? this with { Upgrade = upgrade with { InConflict = conflicts.Count > 0 ? [.. conflicts] : null } }
            : this;

    /// <summary>
    /// The upgrade kept open while its current part waits on conflicts: <paramref name="parts"/> are kept, and Done
    /// names only the parts whose merge is committed. Written when a part's merge stops at conflicts; the run after
    /// the resolution takes the part again, and Done takes it once its merge is committed.
    /// </summary>
    public Manifest WithPartInConflict(string to, IReadOnlyList<string> parts, IReadOnlyList<string>? inConflict = null) =>
        this with
        {
            Upgrade = new UpgradeInProgress
            {
                To = to,
                Parts = [.. parts],
                Done = [.. Upgrade?.Done ?? []],
                InConflict = inConflict is { Count: > 0 } ? [.. inConflict] : null,
            },
        };

    /// <summary>
    /// The upgrade kept open while its current part waits on a red build: the part is written in the tree and named here,
    /// the parts merged before stay in Done, and the version does not move. A person fixes the build and runs
    /// <c>dotskit upgrade --continue</c>, which takes the same part again.
    /// </summary>
    public Manifest WithPausedOnGate(string to, string part, IReadOnlyList<string> parts) =>
        this with { Upgrade = new UpgradeInProgress { To = to, Parts = [.. parts], Done = [.. Upgrade?.Done ?? []], PausedOnGate = part } };

    /// <summary>
    /// The upgrade kept open while its current part waits on conflicts: <paramref name="parts"/> are kept, and Done
    /// names only the parts whose merge is committed. Written when a part's merge stops at conflicts; the run after
    /// the resolution takes the part again, and Done takes it once its merge is committed.
    /// </summary>
    public Manifest WithPartInConflict(string to, IReadOnlyList<string> parts) =>
        this with { Upgrade = new UpgradeInProgress { To = to, Parts = [.. parts], Done = [.. Upgrade?.Done ?? []] } };

    /// <summary>
    /// The parameters of the whole solution a command names with another value than the solution has, the
    /// template's default counting as a value: a service cannot change them, and dropping them would be silent.
    /// </summary>
    public IReadOnlyList<string> OtherSolutionValues(TemplateArgs command) =>
        [.. TemplateArgs.SolutionOnly.Where(n => command.Has(n)
            && !string.Equals(SolutionArgs[n], command[n], StringComparison.OrdinalIgnoreCase))];
}

/// <summary>An upgrade made a part at a time: where it goes and which parts are merged.</summary>
internal sealed record UpgradeInProgress
{
    [JsonPropertyName("_comment_to")]
    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    public string ToComment => "The release the upgrade goes to";

    public required string To { get; init; }

    [JsonPropertyName("_comment_done")]
    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    public string DoneComment => "The parts merged so far: shared - the root and deploy - then common and each project of src/common, capabilities, then each service folder";

    public required List<string> Done { get; init; }

    [JsonPropertyName("_comment_parts")]
    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    public string PartsComment => "Every part of the upgrade in its order, taken at its first run from the solution and the template's next output: a project the template adds is a part of its own";

    public List<string>? Parts { get; init; }

    [JsonPropertyName("_comment_pausedOnGate")]
    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    public string? PausedOnGateComment => PausedOnGate is null ? null
        : "The part whose build failed after it was written (ADR-010): the tree keeps what was written, and dotskit upgrade --continue checks no merge is open and the build passes, then takes the part again";

    /// <summary>
    /// The part the run stopped on for a red build: written in the tree, not committed, and no part of Done. A person
    /// fixes the build, commits if the fix needs it, and <c>--continue</c> takes the same part again once it builds.
    /// </summary>
    public string? PausedOnGate { get; init; }

    [JsonPropertyName("_comment_inConflict")]
    [SuppressMessage(Suppressions.Performance, "CA1822", Justification = Suppressions.JsonMetadataKey)]
    public string? InConflictComment => InConflict is null ? null
        : "The files the merge of the part left in conflict, as the run that stopped wrote them: the run after the resolution names each one that is still in conflict, so a person sees what is left of the set";

    /// <summary>
    /// The files the merge of the current part left in conflict, as the stopping run saw them: the run after the
    /// resolution compares them with the files still unmerged, so a person is told what of the set is left.
    /// </summary>
    public List<string>? InConflict { get; init; }

    /// <summary>Why the next part could not be taken from this upgrade as it is written; null when it can.</summary>
    [JsonIgnore]
    public string? Problem => this switch
    {
        _ when To is null || !Generation.TemplateVersions.IsVersion(To) => $"has an upgrade to no version of the template, but \"{To}\"",
        _ when Done is null => "has an upgrade with no list of the parts done",
        _ when Done.Distinct(StringComparer.Ordinal).Count() != Done.Count => "has an upgrade with a part done twice",
        { Parts: { } parts } when Done.Except(parts, StringComparer.Ordinal).FirstOrDefault() is { } stray => $"has an upgrade with the part {stray} done, which is not among its parts",
        { Parts: { } parts } when parts.Distinct(StringComparer.Ordinal).Count() != parts.Count => "has an upgrade with a part listed twice",
        { Parts: { } parts, PausedOnGate: { } paused } when !parts.Contains(paused) => $"has an upgrade paused on {paused}, which is not among its parts",
        { PausedOnGate: { } paused } when Done.Contains(paused) => $"has an upgrade paused on {paused}, and the part is done already",
        { InConflict: { } files } when files.Distinct(StringComparer.Ordinal).Count() != files.Count => "has a file listed as in conflict twice",
        _ => null,
    };
}

