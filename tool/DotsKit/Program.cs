using DotsKit.Diagnostics;
using DotsKit;
using DotsKit.Commands;
using DotsKit.Generation;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Solutions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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

AppDomain.CurrentDomain.ProcessExit += (_, _) => Folders.RemoveRunFolders();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

ServiceProvider? provider = null;
ILogger? log = null;
string? logFilePath = null;
try
{
    // git runs the driver inside the merge of a command that holds the solution's lock: it takes none, and the sweep
    // of stale run folders is no part of it - git starts one driver per file it merges, and a sweep that walks every
    // dead run's tree would cost that walk once per file of the merge.
    if (args[0] == StyleMergeDriver.Command)
    {
        return await new StyleMergeDriver(new GitMergeFile(new ProcessRunner())).RunAsync(args[1..], cts.Token);
    }

    Folders.RemoveStaleRunFolders();

    var options = Options.Parse(args[0], args[1..]);
    var folder = Folders.RealPath(Directory.GetCurrentDirectory());
    var root = SolutionRoot.Find(folder);
    // ADR-011: the manifest may raise the cooldown and never lower the tool's own; --cooldown 0 is the stated skip.
    var logSettings = DotsKitLogSettings.Resolve(options.Verbose, Environment.GetEnvironmentVariable(DotsKitLogSettings.EnvVar), root);
    logFilePath = logSettings.LogFilePath;
    var runOptions = new DotsKitRunOptions(
        ToolVersion.Current,
        TemplateSource.SourcesFolder is not null,
        new Cooldown(Manifest.ReadCooldown(root), options.CooldownHours),
        () => TemplateSource.SourcesFolder,
        SelfCommand.Of(Environment.ProcessPath, typeof(StyleMergeDriver).Assembly.Location),
        logSettings);

    var services = new ServiceCollection();
    services.AddDotsKit(runOptions);
    provider = services.BuildServiceProvider();
    log = provider.GetRequiredService<ILoggerFactory>().CreateLogger("DotsKit.Cli");
    log.CommandStarted(args[0], folder);

    using var scope = provider.CreateScope();
    using var solutionLock = SolutionLock.TryTake(root ?? folder)
        ?? throw new InvalidOperationException("Another dotskit is running in this solution: wait for it to finish, then run the command again.");
    var code = args[0] switch
    {
        "new" => await scope.ServiceProvider.GetRequiredService<NewCommand>().RunAsync(options, folder, cts.Token),
        "upgrade" => await scope.ServiceProvider.GetRequiredService<UpgradeCommand>().RunAsync(options, folder, cts.Token),
        "init" => await scope.ServiceProvider.GetRequiredService<InitCommand>().RunAsync(options, folder, cts.Token),
        _ => throw new ArgumentException($"Unknown command {args[0]}.\n{Options.Usage}"),
    };
    log.CommandCompleted(args[0], code);
    return (int)code;
}
// An expected failure is one line that says what to do; unexpected failures are logged with full details for bug reports.
catch (OperationCanceledException e)
{
    log?.CommandCancelled(e);
    terminal.Error("Cancelled; nothing was written.");
    return (int)ExitCode.Failed;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    log?.FileSystemError(e);
    terminal.Error($"{e.Message} Nothing was written: close what holds the file, or make it writable, and run again.");
    return (int)ExitCode.Failed;
}
catch (System.ComponentModel.Win32Exception e)
{
    log?.ExternalToolError(e);
    terminal.Error($"{e.Message}: dotskit runs dotnet and git, put both on PATH.");
    return (int)ExitCode.Failed;
}
catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
{
    log?.ExpectedCommandError(e);
    terminal.Error(e is System.Text.Json.JsonException ? $"{Layout.ManifestPath} cannot be read: {e.Message}" : e.Message);
    return (int)ExitCode.Failed;
}
catch (Exception e)
{
    log?.UnhandledException(e);
    var logHint = logFilePath is not null ? $" Details written to {logFilePath}." : " Re-run with --verbose to capture a diagnostic log.";
    terminal.Error($"Unexpected error ({e.GetType().Name}): {e.Message}.{logHint}");
    return (int)ExitCode.Failed;
}
finally
{
    if (provider is not null)
    {
        await provider.DisposeAsync();
    }
}
