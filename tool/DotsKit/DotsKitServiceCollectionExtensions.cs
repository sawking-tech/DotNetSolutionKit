using DotsKit.Commands;
using DotsKit.Generation;
using DotsKit.Ignoring;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Planning;
using DotsKit.Solutions;
using Microsoft.Extensions.DependencyInjection;

namespace DotsKit;

/// <summary>Per-run configuration supplied by the CLI composition root or a test harness.</summary>
internal sealed record DotsKitRunOptions(
    string ToolVersion,
    bool OnSources,
    Cooldown Cooldown,
    Func<string?> SourcesFolder,
    string SelfCommand);

/// <summary>Registers all DotsKit services, ports, and commands into an <see cref="IServiceCollection"/>.</summary>
internal static class DotsKitServiceCollectionExtensions
{
    public static IServiceCollection AddDotsKit(this IServiceCollection services, DotsKitRunOptions runOptions)
    {
        services.AddSingleton(runOptions);
        services.AddSingleton<HttpClient>();
        services.AddSingleton<Random>(_ => new Random());
        services.AddScoped<IRunWorkspace>(_ => new RunWorkspace());

        // Infrastructure ports
        services.AddScoped<ITerminal, ConsoleTerminal>();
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
        services.AddScoped<ReferenceRepair>();
        services.AddScoped<ITextMerger, GitMergeFile>();
        services.AddScoped<StyleMergeDriver>();
        services.AddScoped<ITemplateReleases, GitTemplateReleases>();

        // State stores, loaders & saga
        services.AddScoped<IPlanStore, FileSystemPlanStore>();
        services.AddScoped<IManifestStore, FileSystemManifestStore>();
        services.AddScoped<IProtectedRegistryLoader, FileSystemProtectedRegistryLoader>();
        services.AddScoped<IUpgradeReportWriter, FileSystemUpgradeReportWriter>();
        services.AddScoped<IUpgradeSaga, UpgradeSaga>();

        // Staging & template source
        services.AddScoped<ITemplateSource>(sp =>
        {
            var http = sp.GetRequiredService<HttpClient>();
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            return new TemplateSource(
                sp.GetRequiredService<IProcessRunner>(),
                new TagArchive(http),
                new ReleaseAge(http),
                new PackageTrust(http),
                () => opts.Cooldown);
        });
        services.AddScoped<IStaging>(sp =>
        {
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            var inner = new Staging(sp.GetRequiredService<ITemplateSource>(), sp.GetRequiredService<ISolutionProjects>());
            return new CachedStaging(inner, opts.ToolVersion, opts.SourcesFolder);
        });

        // Planning & execution
        services.AddScoped<IPlanner>(sp => new Planner(
            sp.GetRequiredService<IStaging>(),
            sp.GetRequiredService<IRenames>(),
            sp.GetRequiredService<IIgnoredFiles>(),
            sp.GetRequiredService<ReferenceRepair>(),
            sp.GetRequiredService<IIgnoreRules>(),
            sp.GetRequiredService<IStyleFormat>(),
            sp.GetRequiredService<IGitPatterns>(),
            sp.GetRequiredService<ITerminal>(),
            planStore: sp.GetRequiredService<IPlanStore>(),
            registryLoader: sp.GetRequiredService<IProtectedRegistryLoader>(),
            workspace: sp.GetRequiredService<IRunWorkspace>()));
        services.AddScoped<PlanReport>();
        services.AddScoped<IGitMerge>(sp => new GitTemplateMerge(
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetRequiredService<DotsKitRunOptions>().SelfCommand));
        services.AddScoped<IPlanWriter, PlanWriter>();
        services.AddScoped<PlanExecution>();

        // Commands
        services.AddScoped<NewCommand>(sp =>
        {
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            return new NewCommand(
                sp.GetRequiredService<IPlanner>(),
                sp.GetRequiredService<PlanExecution>(),
                sp.GetRequiredService<IGit>(),
                opts.ToolVersion,
                opts.OnSources);
        });
        services.AddScoped<UpgradeCommand>(sp =>
        {
            var opts = sp.GetRequiredService<DotsKitRunOptions>();
            return new UpgradeCommand(
                sp.GetRequiredService<IPlanner>(),
                sp.GetRequiredService<PlanExecution>(),
                sp.GetRequiredService<IGit>(),
                sp.GetRequiredService<IIgnoredFiles>(),
                sp.GetRequiredService<IBuilder>(),
                sp.GetRequiredService<IStaging>(),
                sp.GetRequiredService<IGitPatterns>(),
                sp.GetRequiredService<ITerminal>(),
                sp.GetRequiredService<Random>(),
                opts.ToolVersion,
                opts.OnSources,
                sp.GetRequiredService<IUpgradeSaga>(),
                sp.GetRequiredService<IManifestStore>(),
                sp.GetRequiredService<IProtectedRegistryLoader>());
        });
        services.AddScoped<InitCommand>(sp =>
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
