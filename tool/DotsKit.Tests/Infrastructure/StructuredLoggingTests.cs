using System.Text.Json;
using DotsKit.Commands;
using DotsKit.Core.Planning;
using DotsKit.Diagnostics;
using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Solutions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DotsKit.Tests.Infrastructure;

/// <summary>
/// Verifies structured logging configuration (<c>--verbose</c>, <c>DOTSKIT_LOG</c>), JSONL file output with
/// git-exclude and rotation, <see cref="LoggingTerminal"/> capture, and stage start/completion log emission in
/// <see cref="Planner"/> and <see cref="PlanExecution"/>.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class StructuredLoggingTests
{
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, string Category, string Message, Exception? Exception)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void Dispose() { }

        private sealed class CapturingLogger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner.Entries)
                {
                    owner.Entries.Add((logLevel, category, formatter(state, exception), exception));
                }
            }
        }
    }

    [TestCase(false, null, "C:/solution", LogLevel.Information, true)]
    [TestCase(false, null, null, LogLevel.None, false)]
    [TestCase(false, "off", "C:/solution", LogLevel.None, false)]
    [TestCase(true, "none", "C:/solution", LogLevel.None, false)]
    [TestCase(true, null, "C:/solution", LogLevel.Debug, true)]
    [TestCase(false, "info", "C:/solution", LogLevel.Information, true)]
    [TestCase(false, "warn", "C:/solution", LogLevel.Warning, true)]
    [TestCase(false, "error", "C:/solution", LogLevel.Error, true)]
    [TestCase(true, "trace", "C:/solution", LogLevel.Trace, true)]
    public void LogSettings_Resolve_RespectsVerboseFlagEnvironmentAndSolutionRoot(
        bool verbose, string? env, string? solutionRoot, LogLevel expectedLevel, bool expectedEnabled)
    {
        var settings = DotsKitLogSettings.Resolve(verbose, env, solutionRoot);

        settings.MinLevel.ShouldBe(expectedLevel);
        settings.IsEnabled.ShouldBe(expectedEnabled);
        if (expectedEnabled)
        {
            settings.LogFilePath.ShouldNotBeNull();
            settings.LogFilePath.ShouldContain(".dotskit");
            settings.LogFilePath.ShouldEndWith(".jsonl");
        }
        else
        {
            settings.LogFilePath.ShouldBeNull();
        }
    }

    [Test]
    public void Options_Parse_RecognizesVerboseFlag()
    {
        var options = Options.Parse("upgrade", ["--verbose", "--yes"]);

        options.Verbose.ShouldBeTrue();
        options.Yes.ShouldBeTrue();
        options.TemplateArgs.ShouldBeEmpty();
    }

    [Test]
    public async Task JsonLinesFileLoggerProvider_WritesJsonLinesExcludesGitFolderAndRotatesOldLogs()
    {
        await using var ctx = new CliTestExecutionContext();
        var root = ctx.Workspace.NewTemp("sol");
        Directory.CreateDirectory(Path.Combine(root, ".git", "info"));
        var logsDir = Path.Combine(root, ".dotskit", "logs");
        Directory.CreateDirectory(logsDir);
        File.WriteAllText(Path.Combine(logsDir, "dotskit-20260101-000001-000.jsonl"), "{}\n");
        File.WriteAllText(Path.Combine(logsDir, "dotskit-20260101-000002-000.jsonl"), "{}\n");
        File.WriteAllText(Path.Combine(logsDir, "dotskit-20260101-000003-000.jsonl"), "{}\n");

        var logPath = Path.Combine(logsDir, "dotskit-20260101-000004-000.jsonl");
        using (var provider = new JsonLinesFileLoggerProvider(logPath, LogLevel.Debug, solutionRoot: root, maxRetainedFiles: 2))
        {
            var logger = provider.CreateLogger("DotsKit.Test");
            logger.PlanPhaseCompleted("Split", 12);
            logger.UnhandledException(new InvalidOperationException("boom"));
            // Duplicate property keys must not throw; post-dispose writes must be silently ignored.
            provider.Write("DotsKit.Test", LogLevel.Debug, "dup", [new("Key", "1"), new("Key", "2")], null);
            provider.Dispose();
            logger.PlanPhaseStarted("AfterDispose");
        }

        var lines = File.ReadAllLines(logPath);
        lines.Length.ShouldBe(3);

        using var first = JsonDocument.Parse(lines[0]);
        first.RootElement.GetProperty("level").GetString().ShouldBe("Information");
        first.RootElement.GetProperty("properties").GetProperty("Phase").GetString().ShouldBe("Split");
        first.RootElement.GetProperty("properties").GetProperty("ElapsedMs").GetString().ShouldBe("12");

        using var second = JsonDocument.Parse(lines[1]);
        second.RootElement.GetProperty("level").GetString().ShouldBe("Critical");
        var exceptionText = second.RootElement.GetProperty("exception").GetString();
        exceptionText.ShouldNotBeNull();
        exceptionText.ShouldContain("InvalidOperationException: boom");

        var excludeText = File.ReadAllText(Path.Combine(root, ".git", "info", "exclude"));
        excludeText.ShouldContain(".dotskit/logs/");

        // MaxRetainedFiles = 2 keeps the newest previous log + the newly created log.
        Directory.GetFiles(logsDir, "dotskit-*.jsonl").Length.ShouldBe(2);
    }

    [Test]
    public void LoggingTerminal_MirrorsInfoErrorAndConfirmToLoggerAndInner()
    {
        var capture = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(b => b.AddProvider(capture));
        var inner = new RecordingTerminal(confirmAnswer: true);
        var terminal = new LoggingTerminal(inner, factory.CreateLogger<LoggingTerminal>());

        terminal.Info("upgrading 4.0.0");
        terminal.Error("build failed");
        var answer = terminal.Confirm("Continue?");

        answer.ShouldBeTrue();
        inner.Infos.ShouldBe(["upgrading 4.0.0"]);
        inner.Errors.ShouldBe(["build failed"]);
        capture.Entries.ShouldContain(e => e.Level == LogLevel.Information && e.Message.Contains("upgrading 4.0.0", StringComparison.Ordinal));
        capture.Entries.ShouldContain(e => e.Level == LogLevel.Warning && e.Message.Contains("build failed", StringComparison.Ordinal));
        capture.Entries.ShouldContain(e => e.Level == LogLevel.Information && e.Message.Contains("Continue? -> True", StringComparison.Ordinal));
    }

    [Test]
    public async Task PlannerAndPlanExecution_LogStartAndCompletionOfEveryStage()
    {
        await using var ctx = new CliTestExecutionContext();
        var capture = new CapturingLoggerProvider();
        ctx.Services.AddLogging(b =>
        {
            b.ClearProviders();
            b.SetMinimumLevel(LogLevel.Debug);
            b.AddProvider(capture);
        });

        var emptyDir = ctx.Workspace.NewTemp("empty-sol");
        var stagedDir = ctx.Workspace.NewTemp("staged-sol");
        File.WriteAllText(Path.Combine(stagedDir, "README.md"), "hello\n");

        ctx.Register<IStaging, StubStaging>(new StubStaging(stagedDir));
        ctx.Register<IRenames, StubRenames>(new StubRenames());
        ctx.Register<IIgnoredFiles, StubIgnoredFiles>(new StubIgnoredFiles());
        ctx.Register<IIgnoreRules, StubIgnoreRules>(new StubIgnoreRules());
        ctx.Register<IStyleFormat, NoStyleFormat>(new NoStyleFormat());
        ctx.Register<IGitPatterns, StubGitPatterns>(new StubGitPatterns());
        ctx.Register<IPlanWriter, StubPlanWriter>(new StubPlanWriter());
        ctx.Register<IBuilder, StubBuilder>(new StubBuilder());
        ctx.Register<IGit, StubGit>(new StubGit());
        ctx.Register<ITerminal, RecordingTerminal>(new RecordingTerminal(confirmAnswer: true));
        ctx.Register<IUpgradeReportWriter, NullReportWriter>(new NullReportWriter());

        var manifest = new Manifest { Template = "4.0.0", Solution = ["-N", "ST", "-P", "Demo"], Services = [["-S", "Orders"]] };
        var options = Options.Parse("upgrade", ["--yes", "--no-build"]);

        await ctx.ActAsync(async sp =>
        {
            var planner = sp.GetRequiredService<IPlanner>();
            var plan = await planner.BuildAsync(emptyDir, null, manifest, new MergeMode(false, false), CancellationToken.None);
            var execution = sp.GetRequiredService<IPlanExecution>();
            var start = await TreeStart.OfAsync(sp.GetRequiredService<IGit>(), emptyDir, options, CancellationToken.None);
            var (code, written) = await execution.ExecuteAsync(plan, options, start, CancellationToken.None);
            code.ShouldBe(ExitCode.Done);
            written.ShouldBeTrue();
        });

        var messages = capture.Entries.Select(e => e.Message).ToList();
        foreach (var phase in new[] { "From", "To", "WithRegistry", "Split", "Covered", "Build" })
        {
            messages.ShouldContain(m => m.Contains($"Plan phase {phase} started", StringComparison.Ordinal));
            messages.ShouldContain(m => m.Contains($"Plan phase {phase} completed", StringComparison.Ordinal));
        }

        messages.ShouldContain(m => m.Contains("Execution stage started", StringComparison.Ordinal));
        messages.ShouldContain(m => m.Contains("Execution stage completed", StringComparison.Ordinal));
    }

    private sealed class StubStaging(string dir) : IStaging
    {
        public Task<string> BuildAsync(Manifest manifest, bool withSolutionFile, CancellationToken ct, bool enforceQuarantine = true) => Task.FromResult(dir);
    }

    private sealed class StubRenames : IRenames
    {
        public Task<IReadOnlyDictionary<string, string>> FindAsync(string baseDir, string nextDir, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }

    private sealed class StubIgnoredFiles : IIgnoredFiles
    {
        public Task<IReadOnlySet<string>> InAsync(string root, CancellationToken ct) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
    }

    private sealed class StubIgnoreRules : IIgnoreRules
    {
        public Task<IgnoreDecision> DecideAsync(string root, string to, string from, IReadOnlyList<string> candidates, CancellationToken ct) =>
            Task.FromResult(IgnoreDecision.None);
    }

    private sealed class StubGitPatterns : IGitPatterns
    {
        public Task<IReadOnlyList<PatternMatch>> MatchAsync(string root, IReadOnlyList<PatternFile> files, IReadOnlyList<string> candidates, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PatternMatch>>([]);
    }

    private sealed class StubPlanWriter : IPlanWriter
    {
        public Task<WriteResult> WriteAsync(Plan plan, bool mergeStands, CancellationToken ct) => Task.FromResult(WriteResult.Nothing);
    }

    private sealed class StubBuilder : IBuilder
    {
        public Task<ProcessResult> BuildAsync(string root, CancellationToken ct) => Task.FromResult(new ProcessResult(0, "", ""));
    }

    private sealed class StubGit : IGit
    {
        public Task<bool> IsCleanAsync(string root, CancellationToken ct) => Task.FromResult(true);
        public Task<string?> CleanHeadAsync(string root, CancellationToken ct) => Task.FromResult<string?>("head");
        public Task<IReadOnlyList<string>> HiddenChangesAsync(string root, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsRepositoryAsync(string root, CancellationToken ct) => Task.FromResult(true);
        public Task<string> PrefixAsync(string root, CancellationToken ct) => Task.FromResult("");
        public Task<(string Commit, string Previous)?> CommitUncommittedAsync(string root, string message, CancellationToken ct) => Task.FromResult<(string, string)?>(null);
        public Task UncommitAsync(string root, string commit, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> MergeInProgressAsync(string root, CancellationToken ct) => Task.FromResult(false);
        public Task<IReadOnlySet<string>> ConflictsAsync(string root, CancellationToken ct) => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task CommitAsync(string root, string message, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class RecordingTerminal(bool confirmAnswer) : ITerminal
    {
        public List<string> Infos { get; } = [];
        public List<string> Errors { get; } = [];
        public void Info(string line) => Infos.Add(line);
        public void Error(string line) => Errors.Add(line);
        public bool CanAsk => true;
        public bool Confirm(string question) => confirmAnswer;
    }

    private sealed class NullReportWriter : IUpgradeReportWriter
    {
        public string? Write(Plan plan, WriteResult written, ProcessResult? build) => null;
    }
}
