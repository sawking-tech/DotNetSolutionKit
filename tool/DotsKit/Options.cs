namespace DotsKit;

/// <summary>The tool's own options; every other argument goes to the template as it is.</summary>
internal sealed class Options
{
    public const string Usage = """
        dotskit - makes a solution with DotNetSolutionKit, adds services and flags to it and upgrades it, keeping your changes.

          dotskit new -N MyCompany -P MyProduct -S Orders   in a folder with no solution: make one with this service
          dotskit new -S Billing --storage true             in a solution: add a service; it takes the solution's names
          dotskit new -S Orders --mongodb true              in a solution: add a flag to a service it has
          dotskit init                                      in a solution made without dotskit: describe it in its manifest
          dotskit upgrade                                   in a solution: bring it to this version of the template, a part at a time until its conflicts
          dotskit upgrade --continue                        in a solution: continue the upgrade stopped at its conflicts
          dotskit upgrade --to 2.3.0                        in a solution: bring it to an earlier release, a step at a time

        Every command shows what it will change and asks before writing.
          --yes                     write without asking (CI)
          --force                   in a conflict take the template's side; your lines stay in git history
          --no-build                do not build the solution after writing
          --allow-dirty             new, upgrade, init (a no-op): run on a working tree with uncommitted changes, committed beside the run and taken into the merge
          --template-version 2.x.y  init: the version a solution was made by, where it does not say
          --to 2.x.y                upgrade: the release to go to, not newer than the tool
          --conflict-style zdiff3   mark a conflict with its base (|||||||), for an IDE that reads it; plain is the default
          --all-at-once             upgrade: every part in one merge, instead of the shared files first, then a service at a time
          --continue                upgrade: continue the upgrade stopped at its conflicts
          --part <part>             upgrade: the part this run takes - shared, common/<project>, capabilities or a service folder's last name
          --verbose                 write debug-level diagnostic logs (including external commands) to .dotskit/logs/ (also configurable via DOTSKIT_LOG=trace|debug|info|warn|error|off)
        """;

    private const string YesOption = "--yes";
    private const string ForceOption = "--force";
    private const string NoBuildOption = "--no-build";
    private const string AllowDirtyOption = "--allow-dirty";
    private const string TemplateVersionOption = "--template-version";
    private const string ToOption = "--to";
    private const string ConflictStyleOption = "--conflict-style";
    private const string CooldownOption = "--cooldown";
    private const string AllAtOnceOption = "--all-at-once";
    private const string PartOption = "--part";
    private const string ContinueOption = "--continue";
    private const string VerboseOption = "--verbose";

    /// <summary>The value of --conflict-style that marks a conflict with its base, as zdiff3 writes it.</summary>
    public const string Zdiff3Style = "zdiff3";

    public bool Yes { get; private init; }
    public bool Force { get; private init; }
    public bool NoBuild { get; private init; }
    public bool AllowDirty { get; private init; }
    public string? TemplateVersion { get; private init; }
    public string? To { get; private init; }

    /// <summary>--all-at-once: the upgrade merges every part at once, not a part at a time.</summary>
    public bool AllAtOnce { get; private init; }

    public string? Part { get; private init; }

    /// <summary>--continue: the upgrade goes on from the part that stopped at its conflicts, as the manifest records it.</summary>
    public bool Continue { get; private init; }

    /// <summary>--verbose: enables diagnostic structured logging to stderr and <c>.dotskit/logs/</c>.</summary>
    public bool Verbose { get; private init; }

    /// <summary>--conflict-style zdiff3: a conflict is marked with its base, as zdiff3 writes it; plain is the default.</summary>
    public bool MarkBase { get; private init; }

    /// <summary>
    /// --cooldown: ADR-011, section 3. 0 skips the wait for a young release, and the run says what it skips; any other
    /// value is a floor the manifest may raise but never lower. Null leaves the manifest in charge.
    /// </summary>
    public int? CooldownHours { get; private init; }

    public List<string> TemplateArgs { get; private init; } = [];

    /// <summary>The options of <paramref name="command"/>, refusing one that belongs to another command.</summary>
    public static Options Parse(string command, IReadOnlyList<string> args)
    {
        var options = Parse(args);
        if (options.TemplateVersion is not null && command != "init")
        {
            throw new ArgumentException($"{TemplateVersionOption} is an option of dotskit init.");
        }

        if (options.To is not null && command != "upgrade")
        {
            throw new ArgumentException($"{ToOption} is an option of dotskit upgrade.");
        }

        if ((options.AllAtOnce || options.Part is not null || options.Continue) && command != "upgrade")
        {
            throw new ArgumentException($"{AllAtOnceOption}, {PartOption} and {ContinueOption} are options of dotskit upgrade.");
        }

        if (options.AllAtOnce && options.Part is not null)
        {
            throw new ArgumentException($"{PartOption} takes one part, {AllAtOnceOption} every part: leave out one of them.");
        }

        if (options.AllowDirty && command is not ("upgrade" or "new" or "init"))
        {
            throw new ArgumentException($"{AllowDirtyOption} is an option of dotskit new, dotskit upgrade and dotskit init.");
        }

        if (command == "init" && args.Any(a => Is(a, ConflictStyleOption)))
        {
            throw new ArgumentException($"{ConflictStyleOption} is an option of dotskit new and dotskit upgrade: init merges nothing.");
        }

        return options;
    }

    public static Options Parse(IReadOnlyList<string> args)
    {
        string[] flags = [YesOption, ForceOption, NoBuildOption, AllowDirtyOption, AllAtOnceOption, ContinueOption, VerboseOption];
        var (templateVersion, afterVersion) = Valued(args, TemplateVersionOption);
        var (to, afterTo) = Valued(afterVersion, ToOption);
        var (part, afterPart) = Valued(afterTo, PartOption);
        var (style, afterStyle) = Valued(afterPart, ConflictStyleOption);
        var (cooldown, rest) = Valued(afterStyle, CooldownOption);
        int? cooldownHours = null;
        if (cooldown is not null)
        {
            if (!int.TryParse(cooldown, System.Globalization.CultureInfo.InvariantCulture, out var hours) || hours < 0)
            {
                throw new ArgumentException($"{CooldownOption} {cooldown}: name the hours a release waits, or 0 to take it once published.");
            }

            cooldownHours = hours;
        }
        if (style is not null and not (Zdiff3Style or "plain"))
        {
            throw new ArgumentException($"{ConflictStyleOption} {style}: name plain or {Zdiff3Style}.");
        }

        return new Options
        {
            Yes = rest.Any(a => Is(a, YesOption)),
            Force = rest.Any(a => Is(a, ForceOption)),
            NoBuild = rest.Any(a => Is(a, NoBuildOption)),
            AllowDirty = rest.Any(a => Is(a, AllowDirtyOption)),
            TemplateVersion = templateVersion,
            To = to,
            Part = part,
            AllAtOnce = rest.Any(a => Is(a, AllAtOnceOption)),
            Continue = rest.Any(a => Is(a, ContinueOption)),
            Verbose = rest.Any(a => Is(a, VerboseOption)),
            MarkBase = style == Zdiff3Style,
            CooldownHours = cooldownHours,
            TemplateArgs = [.. rest.Where(a => !flags.Any(f => Is(a, f)))],
        };
    }

    /// <summary>The value of an option that takes one, and the arguments without the two.</summary>
    private static (string? Value, IReadOnlyList<string> Others) Valued(IReadOnlyList<string> args, string option)
    {
        var at = -1;
        for (var i = 0; i < args.Count; i++)
        {
            if (Is(args[i], option))
            {
                at = i;
                break;
            }
        }
        if (at < 0)
        {
            return (null, args);
        }

        if (at + 1 >= args.Count)
        {
            throw new ArgumentException($"{option} needs a value: {option} {option switch { PartOption => "Orders", ConflictStyleOption => Zdiff3Style, CooldownOption => "0", _ => "2.7.0" }}.");
        }

        for (var i = at + 2; i < args.Count; i++)
        {
            if (Is(args[i], option))
            {
                throw new ArgumentException($"{option} is given more than once: name it once.");
            }
        }

        return (args[at + 1], [.. args.Take(at), .. args.Skip(at + 2)]);
    }

    private static bool Is(string arg, string option) => string.Equals(arg, option, StringComparison.OrdinalIgnoreCase);
}
