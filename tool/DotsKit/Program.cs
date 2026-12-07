using DotsKit;
using DotsKit.Commands;
using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Planning;
using DotsKit.Solutions;

// The composition root: the one place the tool's parts are put together.
var terminal = new ConsoleTerminal();
if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    terminal.Info(Options.Usage);
    return (int)ExitCode.Done;
}
if (args[0] is "--version" or "version")
{
    terminal.Info(ToolVersion.Current);
    return (int)ExitCode.Done;
}

var runner = new ProcessRunner();
var projects = new SolutionProjects(runner);
using var http = new HttpClient();
// The cooldown is read when a template is installed: the options and the manifest are known by then, not here.
Cooldown? cooldown = null;
var staging = new CachedStaging(new Staging(new TemplateSource(runner, new TagArchive(http), new ReleaseAge(http), new PackageTrust(http), () => cooldown ??= new Cooldown(null, null)), projects), ToolVersion.Current, () => TemplateSource.SourcesFolder);
var builder = new DotnetBuilder(runner);
var repair = new ReferenceRepair(new RepairWriter(), builder, new SolutionTypesOnDisk());
var ignoredFiles = new GitIgnoredFiles(runner);
var styleFormat = new DotnetFormat(runner, TemplateStyleSource.Text);
var patterns = new GitPatterns(runner);
var planner = new Planner(staging, new GitRenames(runner), ignoredFiles, repair, new IgnoreRules(new GitIgnorePatterns(runner)), styleFormat, patterns, terminal);
var report = new PlanReport(terminal);
var git = new Git(runner);
var self = SelfCommand.Of(Environment.ProcessPath, typeof(StyleMergeDriver).Assembly.Location);
var writer = new PlanWriter(projects, new GitTemplateMerge(runner, self), repair);
var execution = new PlanExecution(report, writer, builder, repair, terminal, git);

AppDomain.CurrentDomain.ProcessExit += (_, _) => Folders.RemoveRunFolders();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};
try
{
    // git runs the driver inside the merge of a command that holds the solution's lock: it takes none, and the sweep
    // of stale run folders is no part of it - git starts one driver per file it merges, and a sweep that walks every
    // dead run's tree would cost that walk once per file of the merge.
    if (args[0] == StyleMergeDriver.Command)
    {
        return await new StyleMergeDriver(new GitMergeFile(runner)).RunAsync(args[1..], cts.Token);
    }

    Folders.RemoveStaleRunFolders();

    var options = Options.Parse(args[0], args[1..]);
    var random = new Random();
    var folder = Folders.RealPath(Directory.GetCurrentDirectory());
    // ADR-011: the manifest may raise the cooldown and never lower the tool's own; --cooldown 0 is the stated skip.
    cooldown = new Cooldown(Manifest.ReadCooldown(SolutionRoot.Find(folder)), options.CooldownHours);
    using var solutionLock = SolutionLock.TryTake(SolutionRoot.Find(folder) ?? folder)
        ?? throw new InvalidOperationException("Another dotskit is running in this solution: wait for it to finish, then run the command again.");
    var code = args[0] switch
    {
        "new" => await new NewCommand(planner, execution, git, ToolVersion.Current, TemplateSource.SourcesFolder is not null).RunAsync(options, folder, cts.Token),
        "upgrade" => await new UpgradeCommand(planner, execution, git, ignoredFiles, builder, staging, patterns, terminal, random, ToolVersion.Current,
            TemplateSource.SourcesFolder is not null).RunAsync(options, folder, cts.Token),
        "init" => await new InitCommand(staging, projects, new GitTemplateReleases(runner), terminal, ToolVersion.Current, TemplateSource.SourcesFolder is not null).RunAsync(options, folder, cts.Token),
        _ => throw new ArgumentException($"Unknown command {args[0]}.\n{Options.Usage}"),
    };
    return (int)code;
}
// An expected failure is one line that says what to do; a stack trace is for a bug.
// A cancel or a failure of files reaches here before anything is written or after the write was put back;
// a cancel of the build after the write is the command's own.
catch (OperationCanceledException)
{
    terminal.Error("Cancelled; nothing was written.");
    return (int)ExitCode.Failed;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    terminal.Error($"{e.Message} Nothing was written: close what holds the file, or make it writable, and run again.");
    return (int)ExitCode.Failed;
}
catch (System.ComponentModel.Win32Exception e)
{
    terminal.Error($"{e.Message}: dotskit runs dotnet and git, put both on PATH.");
    return (int)ExitCode.Failed;
}
catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
{
    terminal.Error(e is System.Text.Json.JsonException ? $"{Layout.ManifestPath} cannot be read: {e.Message}" : e.Message);
    return (int)ExitCode.Failed;
}
