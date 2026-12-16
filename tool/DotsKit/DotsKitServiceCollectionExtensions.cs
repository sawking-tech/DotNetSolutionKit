using System.Net;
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

namespace DotsKit;

/// <summary>Per-run configuration supplied by the CLI composition root or a test harness.</summary>
internal sealed record DotsKitRunOptions(
    string ToolVersion,
    bool OnSources,
    Cooldown Cooldown,
    Func<string?> SourcesFolder,
    string SelfCommand,
    DotsKitLogSettings? LogSettings = null);

/// <summary>Registers all DotsKit services, ports, and commands into an <see cref="IServiceCollection"/>.</summary>
internal static class DotsKitServiceCollectionExtensions
{
    public static IServiceCollection AddDotsKit(this IServiceCollection services, DotsKitRunOptions runOptions)
    {
        // Root singletons (no dependencies on overridable ports): immutable options, system clock, and RNG.
        services.AddSingleton(runOptions);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IRandom, SystemRandom>();
        services.AddScoped<IRunWorkspace>(_ => new RunWorkspace());

        var logSettings = runOptions.LogSettings ?? DotsKitLogSettings.Disabled;
        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(logSettings.IsEnabled ? logSettings.MinLevel : LogLevel.None);
        });
        if (logSettings.IsEnabled && logSettings.LogFilePath is { } logFile)
        {
            services.AddSingleton<ILoggerProvider>(sp => new JsonLinesFileLoggerProvider(
                logFile,
                logSettings.MinLevel,
                logSettings.SolutionRoot,
                sp.GetRequiredService<TimeProvider>()));
        }

        // Infrastructure ports: ConsoleTerminal is wrapped by LoggingTerminal so all user-visible output is captured in the log file.
        services.AddScoped<ConsoleTerminal>();
        services.AddScoped<ITerminal>(sp => new LoggingTerminal(
            sp.GetRequiredService<ConsoleTerminal>(),
            sp.GetRequiredService<ILogger<LoggingTerminal>>()));
        services.AddScoped<IProcessRunner, ProcessRunner>();
        services.AddScoped<ISolutionProjects, SolutionProjects>();
        services.AddScoped<IGit, Git>();
        services.AddScoped<IRenames, GitRenames>();
        services.AddScoped<IIgnoredFiles, GitIgnoredFiles>();
        services.AddScoped<IIgnorePatterns, GitIgnorePatterns>();
        services.AddScoped<IIgnoreRules, IgnoreRules>();
        services.AddScoped<IGitPatterns, GitPatterns>();
        services.AddScoped<IStyleFormat>(sp => new DotnetFormat(sp.GetRequiredService<IProcessRunner>(), TemplateStyleSource.Text));
        services.AddScoped<IBuilder, DotnetBuilder>();
        services.AddScoped<ISdkChecker, DotnetSdkChecker>();
        services.AddScoped<IRepairWriter, RepairWriter>();
        services.AddScoped<ISolutionTypes, SolutionTypesOnDisk>();
        services.AddScoped<ISolutionRootLocator, FileSystemSolutionRootLocator>();
        services.AddScoped<IReferenceRepair, ReferenceRepair>();
        services.AddScoped<ITextMerger, GitMergeFile>();
        services.AddTransient<StyleMergeDriver>();
        services.AddScoped<ITemplateReleases, GitTemplateReleases>();
        services.AddTransient<TransientHttpRetryHandler>();
        services.AddHttpClient<ITagArchive, TagArchive>().AddHttpMessageHandler<TransientHttpRetryHandler>();
        services.AddHttpClient<IReleaseAge, ReleaseAge>()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
            .AddHttpMessageHandler<TransientHttpRetryHandler>();
        services.AddHttpClient<IPackageTrust, PackageTrust>().AddHttpMessageHandler<TransientHttpRetryHandler>();

        // State stores, loaders & saga
        services.AddScoped<IPlanStore, FileSystemPlanStore>();
        services.AddScoped<IManifestStore, FileSystemManifestStore>();
        services.AddScoped<IProtectedRegistryLoader, FileSystemProtectedRegistryLoader>();
        services.AddScoped<IUpgradeReportWriter, FileSystemUpgradeReportWriter>();
        services.AddScoped<IUpgradeSaga, UpgradeSaga>();

        // Staging & template source
        services.AddScoped<ITemplateSource>(sp =>
        {
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            return new TemplateSource(
                sp.GetRequiredService<IProcessRunner>(),
                sp.GetRequiredService<ITagArchive>(),
                sp.GetRequiredService<IReleaseAge>(),
                sp.GetRequiredService<IPackageTrust>(),
                () => opts.Cooldown);
        });
        services.AddScoped<IStaging>(sp =>
        {
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            var inner = new Staging(sp.GetRequiredService<ITemplateSource>(), sp.GetRequiredService<ISolutionProjects>());
            return new CachedStaging(
                inner,
                opts.ToolVersion,
                opts.SourcesFolder,
                sp.GetRequiredService<IReleaseAge>(),
                () => opts.Cooldown);
        });

        // Planning & execution
        services.AddScoped<PlannerServices>();
        services.AddScoped<IPlanBuilderFactory, PlanBuilderFactory>();
        services.AddScoped<IPlanner>(sp => new Planner(
            sp.GetRequiredService<IPlanBuilderFactory>(),
            sp.GetRequiredService<ITerminal>(),
            logger: sp.GetRequiredService<ILogger<Planner>>()));
        services.AddScoped<IPlanReport, PlanReport>();
        services.AddScoped<IGitMerge>(sp => new GitTemplateMerge(
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetRequiredService<DotsKitRunOptions>().SelfCommand));
        services.AddScoped<IPlanWriter, PlanWriter>();
        services.AddScoped<IPlanExecution, PlanExecution>();

        // Commands
        services.AddScoped(sp =>
        {
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            return new NewCommand(
                sp.GetRequiredService<IPlanner>(),
                sp.GetRequiredService<IPlanExecution>(),
                sp.GetRequiredService<IGit>(),
                opts.ToolVersion,
                opts.OnSources);
        });
        services.AddScoped<UpgradeServices>();
        services.AddScoped(sp => new UpgradeCommand(
            sp.GetRequiredService<IPlanner>(),
            sp.GetRequiredService<IPlanExecution>(),
            sp.GetRequiredService<IUpgradeSaga>(),
            sp.GetRequiredService<UpgradeServices>(),
            sp.GetRequiredService<DotsKitRunOptions>()));
        services.AddScoped(sp =>
        {
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            return new InitCommand(
                sp.GetRequiredService<IStaging>(),
                sp.GetRequiredService<ISolutionProjects>(),
                sp.GetRequiredService<ITemplateReleases>(),
                sp.GetRequiredService<ITerminal>(),
                opts.ToolVersion,
                opts.OnSources);
        });

        return services;
    }
}
