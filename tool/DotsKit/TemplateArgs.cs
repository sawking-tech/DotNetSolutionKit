using System.Text.RegularExpressions;

namespace DotsKit;

/// <summary>
/// The arguments of a generation as named parameters of the template. Short names (<c>-S</c>, <c>-I</c>) and
/// long ones in any case (<c>--Storage</c>, <c>--storage</c>, <c>--api-gateway</c>) map to the parameter's own
/// name, so two commands compare by meaning.
/// </summary>
internal sealed partial class TemplateArgs
{
    private const string On = "true";
    public const string ServiceName = "ServiceNameOrCustom";
    public const string HttpPort = "HttpPort";
    private const string Solution = "Solution";
    private const string Minimal = "Minimal";
    private const string Messaging = "Messaging";
    private const string Notify = "Notify";
    private const string ApiGateway = "ApiGateway";

    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.Ordinal)
    {
        ["-N"] = "NamespaceRoot",
        ["-P"] = "ProductName",
        ["-S"] = ServiceName,
        ["-M"] = Minimal,
        ["-H"] = "Hangfire",
        ["-I"] = "Infisical",
        ["-FF"] = "FeatureFlags",
        ["-CH"] = "ClickHouse",
        ["-A"] = ApiGateway,
        ["-Ag"] = "Agent",
    };

    /// <summary>The parameters of the template this version of the tool is released with.</summary>
    private static readonly string[] Parameters =
    [
        "NamespaceRoot",
        "ProductName",
        ServiceName,
        Solution,
        Minimal,
        "Hangfire",
        Messaging,
        ApiGateway,
        "Storage",
        "ClickHouse",
        "MongoDB",
        Notify,
        "Audit",
        "TestFramework",
        "Agent",
        "Deploy",
        "Infisical",
        "Database",
        "Vault",
        "HttpPort",
        "DiffApi",
        "GitHubCiCd",
        "FeatureFlags",
        "HierarchyRules",
        "CodeStyle",
    ];

    /// <summary>One for the whole solution: a service takes them from the solution, a command need not name them.</summary>
    public static readonly string[] SolutionOnly =
        ["NamespaceRoot", "ProductName", "Database", "Deploy", "TestFramework", "Agent", "GitHubCiCd"];

    /// <summary>
    /// A parameter of the solution's root alone: a command asks for it, the solution carries it, and no service
    /// folder takes it. Unlike the rest of <see cref="SolutionOnly"/>, a command may name it on a solution that has
    /// it off - it asks for the file, it does not state a different value of the solution.
    /// </summary>
    public static readonly string[] SolutionFile =
        ["CodeStyle"];

    /// <summary>The secret stores shared by the solution: every service reads its connection settings through them.</summary>
    private static readonly string[] SolutionInfrastructureFlags = ["Infisical", "Vault"];

    /// <summary>Capabilities that belong to one service, with shared files of the solution widened when any service uses them.</summary>
    private static readonly string[] ServiceCapabilityFlags =
        ["DiffApi", "FeatureFlags", "HierarchyRules", "Storage", "ClickHouse", "MongoDB", "Audit", "Hangfire"];

    /// <summary>The flags whose shared files the solution has when any of its services has the capability.</summary>
    private static readonly string[] WidenedFlags = [.. SolutionInfrastructureFlags, .. SolutionFile, .. ServiceCapabilityFlags];

    /// <summary>What says which command made the solution; a manifest keeps neither.</summary>
    private static readonly string[] Mode = [Solution, Minimal];

    /// <summary>The bus of a solution is the strongest of its services': none &lt; rabbitmq:direct &lt; rabbitmq:outbox.</summary>
    private static readonly string[] MessagingOrder = ["none", "rabbitmq:direct", "rabbitmq:outbox"];

    /// <summary>
    /// The template's defaults that are not off or empty: a parameter a command does not name has this value.
    /// Hangfire is on by default, so a service generated without -H has jobs, and the solution needs their part.
    /// </summary>
    private static readonly Dictionary<string, string> Defaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hangfire"] = On,
        [Messaging] = "none",
        ["Database"] = "postgres",
        ["Deploy"] = "compose",
        ["TestFramework"] = "nunit",
        ["Agent"] = "claude",
        ["GitHubCiCd"] = "false",
    };

    /// <summary>The parameters that are not bool: given without a value, they would take "true" for a name.</summary>
    private static readonly HashSet<string> WithValue = new(StringComparer.OrdinalIgnoreCase)
    {
        "NamespaceRoot", "ProductName", ServiceName, HttpPort, Messaging, Notify, "Database", "Deploy", "TestFramework", "Agent",
    };

    /// <summary>The parameters that name: the template puts their values into namespaces, types and paths.</summary>
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase) { "NamespaceRoot", "ProductName", ServiceName };

    /// <summary>A name of C#: identifiers by dots. The template writes it into code and file names as it is.</summary>
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*\z")]
    private static partial Regex DottedName();

    /// <summary>A port: one to five digits.</summary>
    [GeneratedRegex(@"^[0-9]{1,5}\z")]
    private static partial Regex PortNumber();

    /// <summary>The bus: none, or a transport and a delivery by a colon, as the template names its choices.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9]+(:[A-Za-z0-9]+)?\z")]
    private static partial Regex Transport();

    /// <summary>A bool or a choice of the template, one or several by | or a comma.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9]+([|,][A-Za-z0-9]+)*\z")]
    private static partial Regex Choice();

    private readonly List<KeyValuePair<string, string>> _values;

    private TemplateArgs(List<KeyValuePair<string, string>> values) => _values = values;

    public static TemplateArgs Empty { get; } = new([]);

    public static TemplateArgs Parse(IReadOnlyList<string> args)
    {
        var values = new List<KeyValuePair<string, string>>();
        for (var i = 0; i < args.Count; i++)
        {
            var name = Canonical(args[i]) ?? throw new ArgumentException($"Not a parameter of the template: {args[i]}");
            // A flag with no value is a bool switched on; --Solution is written that way.
            var hasValue = i + 1 < args.Count && !args[i + 1].StartsWith('-');
            if (!hasValue && WithValue.Contains(name))
            {
                throw new ArgumentException($"{args[i]} needs a value.");
            }

            var value = hasValue ? args[++i] : On;
            if (WhyNotAValue(name, value) is { } why)
            {
                throw new ArgumentException($"{args[i - (hasValue ? 1 : 0)]} {value}: {why}");
            }

            values.Add(new(name, value));
        }
        return new TemplateArgs(values);
    }

    /// <summary>
    /// Why a value cannot be given to the parameter: the template writes a name into code and paths, so a value is
    /// checked by the kind of its parameter, whether it comes from a command or from a manifest in the repository.
    /// </summary>
    private static string? WhyNotAValue(string name, string value) => name switch
    {
        _ when Names.Contains(name) => DottedName().IsMatch(value) ? null : "a name is letters, digits and _ in parts by dots, as a namespace of C#.",
        HttpPort => PortNumber().IsMatch(value) && int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535
            ? null
            : "a port is a number from 1 to 65535.",
        Messaging => Transport().IsMatch(value) ? null : "the bus is none, rabbitmq:outbox or rabbitmq:direct.",
        _ => Choice().IsMatch(value) ? null : "a value of the template is letters and digits.",
    };

    /// <summary>
    /// The template's own name of a parameter, whatever form it was given in. dotnet new tells case apart; the
    /// tool does not, so a command keeps working when the template moves its names to lower case.
    /// </summary>
    private static string? Canonical(string arg)
    {
        if (ShortNames.TryGetValue(arg, out var name))
        {
            return name;
        }

        if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length <= 2)
        {
            return null;
        }

        var key = arg[2..].Replace("-", "", StringComparison.Ordinal);
        return Parameters.FirstOrDefault(p => string.Equals(p, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The value a generation with these arguments has: the one given, or the template's default.</summary>
    public string? this[string name] => _values.LastOrDefault(v => Is(v.Key, name)).Value ?? Defaults.GetValueOrDefault(name);

    public bool Has(string name) => _values.Any(v => Is(v.Key, name));

    public bool IsOn(string name) => string.Equals(this[name], On, StringComparison.OrdinalIgnoreCase);

    public string Service => this[ServiceName] ?? throw new ArgumentException("A service is named with -S.");

    public bool HasService => Has(ServiceName);

    /// <summary>A command that asks for the solution: <c>--Solution</c>, or <c>-M false</c> of earlier versions.</summary>
    public bool AsksForSolution => IsOn(Solution) || string.Equals(this[Minimal], "false", StringComparison.OrdinalIgnoreCase);

    public int? Port => int.TryParse(this[HttpPort], out var port) ? port : null;

    /// <summary>
    /// The arguments with <paramref name="name"/> set to <paramref name="value"/>: in its place when it is there,
    /// at the end when it is new. Keeping the place keeps a manifest the same when the same command runs again.
    /// </summary>
    public TemplateArgs With(string name, string value)
    {
        var at = _values.FindIndex(v => Is(v.Key, name));
        if (at < 0)
        {
            return new([.. _values, new(name, value)]);
        }

        var values = Without(name)._values;
        values.Insert(at, new(_values[at].Key, value));
        return new(values);
    }

    public TemplateArgs Without(params string[] names) => new([.. _values.Where(v => !names.Any(n => Is(v.Key, n)))]);

    /// <summary>These arguments, and those of <paramref name="other"/> over them where both name a parameter.</summary>
    public TemplateArgs JoinedWith(TemplateArgs other) =>
        other._values.Aggregate(this, (args, v) => args.With(v.Key, v.Value));

    /// <summary>What of a command belongs to the solution: everything but the service's name, its port and the mode.</summary>
    public TemplateArgs SolutionPart() => Without([ServiceName, HttpPort, ApiGateway, .. Mode]);

    /// <summary>
    /// What of a command belongs to the service: everything but what is the solution's and the mode. A flag of the
    /// solution's root stays in: it widens the solution (<see cref="WidenBy"/>), and the manifest drops it from the
    /// service it records.
    /// </summary>
    public TemplateArgs ServicePart() => Without([.. SolutionOnly, .. Mode]);

    /// <summary>The service with the solution's secret stores filled in where the service states no choice of its own.</summary>
    public TemplateArgs WithInfrastructureOf(TemplateArgs solution) =>
        SolutionInfrastructureFlags.Where(solution.Has).Where(flag => !Has(flag))
            .Aggregate(this, (args, flag) => args.With(flag, solution[flag]!));

    /// <summary>
    /// The solution with what a service brings outside its folder: its widened flags, its channels of
    /// <c>--Notify</c>, and its bus where it is stronger than the solution's.
    /// </summary>
    public TemplateArgs WidenBy(TemplateArgs service)
    {
        var solution = WidenedFlags.Where(service.IsOn).Aggregate(this, (args, flag) => args.With(flag, On));
        var channels = Channels(this).Union(Channels(service), StringComparer.OrdinalIgnoreCase).ToList();
        if (channels.Count > 0)
        {
            solution = solution.With(Notify, string.Join(',', channels));
        }

        return Rank(service[Messaging]) > Rank(solution[Messaging]) ? solution.With(Messaging, service[Messaging]!) : solution;
    }

    private static string[] Channels(TemplateArgs args) =>
        (args[Notify] ?? "").Split([',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int Rank(string? messaging)
    {
        var normalized = messaging?.ToLowerInvariant() switch
        {
            "direct" => "rabbitmq:direct",
            "outbox" => "rabbitmq:outbox",
            var other => other,
        };
        return Array.FindIndex(MessagingOrder, m => string.Equals(m, normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The command that generates the solution - Common, the root, All.sln - with this service as its first, in
    /// the form the version that runs it takes: <c>--Solution</c>, or <c>-M false</c> before 2.8
    /// (<see cref="Generation.TemplateVersions.HasSolutionFlag"/>, which says when that branch goes).
    /// </summary>
    public static TemplateArgs ForSolution(TemplateArgs solution, TemplateArgs firstService, string version) =>
        Generation.TemplateVersions.HasSolutionFlag(version)
            ? solution.With(ServiceName, firstService.Service).With(Solution, On)
            : solution.With(ServiceName, firstService.Service).With(Minimal, "false");

    /// <summary>
    /// The command that generates a service folder into a solution: the solution's own parameters, then the
    /// service's explicit arguments. No mode: a service folder is what every version generates by default.
    /// </summary>
    public static TemplateArgs ForService(TemplateArgs solution, TemplateArgs service) =>
        solution.Without([.. WidenedFlags, Notify, Messaging]).JoinedWith(service.Without(Mode));

    /// <summary>The arguments the template of <paramref name="version"/> has a parameter for (<see cref="Generation.TemplateVersions.HasParameter"/>).</summary>
    public TemplateArgs ForVersion(string version) =>
        new([.. _values
            .Where(v => Generation.TemplateVersions.HasParameter(version, v.Key))
            .Select(v => string.Equals(v.Key, Messaging, StringComparison.OrdinalIgnoreCase)
                ? new KeyValuePair<string, string>(v.Key, Generation.TemplateVersions.TransportValueFor(version, v.Value))
                : v)]);

    /// <summary>
    /// The arguments in the order the template declares its parameters: the solution's arguments are the same
    /// whatever order its services came in.
    /// </summary>
    public TemplateArgs InTemplateOrder() =>
        new([.. _values.OrderBy(v => Array.FindIndex(Parameters, p => Is(p, v.Key)))]);

    /// <summary>The arguments as stored and as passed to dotnet new: every parameter by its long name.</summary>
    /// <param name="version">
    /// The version of the template that reads them: from 3.0 the long names are in lower case, before it in
    /// PascalCase; a name the template does not know is refused, so the tool names each as its version does.
    /// </param>
    public List<string> ToArgs(string? version = null) =>
        [.. _values.SelectMany(v => new[] { "--" + LongNameOf(v.Key, version), v.Value })];

    /// <summary>The long name of a parameter as a version of the template takes it; the name as written before 3.0 when no version is given.</summary>
    private static string LongNameOf(string name, string? version) =>
        version is not null && Generation.TemplateVersions.NamesFlagsInLowerCase(version)
            ? Generation.TemplateVersions.LowerCaseNameOf(name)
            : name;

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
