using System.Diagnostics.CodeAnalysis;
using DotsKit.Io;

namespace DotsKit.Generation;

/// <summary>Generates with one version of the template.</summary>
internal interface ITemplate
{
    /// <summary>Runs the template in <paramref name="root"/>, its post-actions with it.</summary>
    /// <param name="args">The parameters.</param>
    /// <param name="version">
    /// The version this template is, which names its long parameters: lower case since 3.0, PascalCase before it.
    /// </param>
    /// <param name="root">The folder the solution comes into.</param>
    /// <param name="ct">Cancels the run.</param>
    Task GenerateAsync(TemplateArgs args, string version, string root, CancellationToken ct);

    /// <summary>
    /// Clones this template's already-installed custom hive into a fresh folder so parallel service generations
    /// skip redundant <c>dotnet new install</c> invocations; returns null if not yet installed.
    /// </summary>
    ITemplate? TryCloneInstalled() => null;

    /// <summary>Deletes a temporary cloned hive folder if this instance owns one; no-op for the primary hive.</summary>
    void CleanupClonedHive() { }
}

/// <summary>Makes the template of a version; the version a manifest names may be older than the tool.</summary>
internal interface ITemplateSource
{
    ITemplate Of(string version, bool enforceQuarantine = true);

    /// <summary>A new template of the version with its own hive, for a generation that runs beside another.</summary>
    ITemplate New(string version, bool enforceQuarantine = true);
}

/// <summary>
/// The template installed in a hive of the tool's own, so the templates the user installed stay as they are.
/// The package comes from nuget.org by version; a release before it was there, from its tag on GitHub
/// (<see cref="TagArchive"/>); a folder of the template's sources stands in for it when the tool runs against the
/// template being developed (<see cref="TemplateSource.SourcesFolder"/>).
/// </summary>
/// <param name="runsScripts">
/// The version has the post-action that adds a service to All.sln by a command, and takes --allow-scripts for it;
/// a version without one refuses the option (<see cref="TemplateVersions.AddsServiceToSolution"/>).
/// </param>
/// <param name="runner">Runs dotnet new install and dotnet new.</param>
/// <param name="package">What <c>dotnet new install</c> takes: a package and its version, or a folder; found once, on the first use.</param>
/// <param name="preinstalledHive">Optional cloned hive folder already populated by a previous <c>dotnet new install</c>.</param>
[SuppressMessage(Suppressions.Design, "CA1001", Justification = Suppressions.NothingToRelease)]
internal sealed class DotnetNewTemplate(Func<CancellationToken, Task<string>> package, bool runsScripts, IProcessRunner runner, string? preinstalledHive = null) : ITemplate
{
    private const string ShortName = "DotNetSolutionKit";

    /// <summary>
    /// dotnet new's code for a post-action it does not run: a version before 2.8 names manual-add-projects.sh in
    /// one, and the tool adds the service to All.sln itself (<see cref="Staging"/>).
    /// </summary>
    private const int ManualPostAction = 105;

    private readonly string _hive = preinstalledHive ?? Folders.NewTemp("hive");
    private readonly bool _isClonedHive = preinstalledHive is not null;
    /// <summary>One dotnet new at a time in this hive.</summary>
    private readonly SemaphoreSlim _generating = new(1, 1);
    /// <summary>The one install of this hive: the base and the next tree of one version may ask for it at once.</summary>
    private readonly Lock _installing = new();
    private Task? _install = preinstalledHive is not null ? Task.CompletedTask : null;

    public ITemplate? TryCloneInstalled()
    {
        Task? install;
        lock (_installing)
        {
            install = _install;
        }

        if (install is not { IsCompletedSuccessfully: true } || !Directory.Exists(_hive) || !_generating.Wait(0))
        {
            return null;
        }

        try
        {
            var clonedHive = Folders.NewTemp("hive-clone");
            Folders.Copy(_hive, clonedHive);
            return new DotnetNewTemplate(package, runsScripts, runner, clonedHive);
        }
        finally
        {
            _generating.Release();
        }
    }

    public async Task GenerateAsync(TemplateArgs args, string version, string root, CancellationToken ct)
    {
        await InstallOnceAsync(ct);
        // One dotnet new at a time in a hive: two write its cache at once, and Windows refuses the second. Trees of
        // two versions have two hives and still go side by side.
        await _generating.WaitAsync(ct);
        try
        {
            await RunAsync(args, version, root, ct);
        }
        finally
        {
            _generating.Release();
        }
    }

    public void CleanupClonedHive()
    {
        if (!_isClonedHive)
        {
            return;
        }

        try
        {
            Folders.DeleteTree(_hive);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A transient lock (AV/indexer on Windows) must not fail a succeeded staging run or mask an exception;
            // the run folder cleanup sweeps any leftover hive on exit or on the next invocation.
        }
    }

    private async Task RunAsync(TemplateArgs args, string version, string root, CancellationToken ct)
    {
        Directory.CreateDirectory(root);
        List<string> command = ["new", ShortName, .. args.ToArgs(version), "--output", root, .. ScriptsAllowed(), "--debug:custom-hive", _hive];
        var result = await runner.RunAsync("dotnet", command, root, ct);
        if (result.Code != 0 && !(result.Code == ManualPostAction && !runsScripts))
        {
            throw new InvalidOperationException($"dotnet {string.Join(' ', command)} exited with {result.Code}:\n{(string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error).Trim()}");
        }
    }

    private string[] ScriptsAllowed() => runsScripts ? ["--allow-scripts", "yes"] : [];

    private Task InstallOnceAsync(CancellationToken ct)
    {
        Task install;
        lock (_installing)
        {
            if (_install is null || _install.IsFaulted || _install.IsCanceled)
            {
                _install = InstallAsync();
            }

            install = _install;
        }

        return install.WaitAsync(ct);
    }

    private async Task InstallAsync()
    {
        var source = await package(CancellationToken.None);
        try
        {
            await runner.RunCheckedAsync("dotnet", ["new", "install", source, "--force", "--debug:custom-hive", _hive],
                Path.GetTempPath(), CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            // dotnet new reports pages of stderr; what a person needs is the one likely cause and where the releases are.
            throw new InvalidOperationException($"The template {source} could not be installed: a release of this version may not exist - "
                + $"name one of {Repository.Url}/releases - or nuget.org is unreachable.");
        }
    }
}

internal sealed class TemplateSource(IProcessRunner runner, ITagArchive tags, IReleaseAge age, IPackageTrust trust, Func<Cooldown> cooldown) : ITemplateSource
{
    private const string SourcesVariable = "DOTSKIT_TEMPLATE_SOURCE";

    /// <summary>The version a manifest records when the tool ran against the template's sources.</summary>
    public const string SourcesVersion = "source";

    /// <summary>The folder of the template's sources, when DOTSKIT_TEMPLATE_SOURCE names one.</summary>
    public static string? SourcesFolder => Environment.GetEnvironmentVariable(SourcesVariable) is { Length: > 0 } folder ? folder : null;

    private readonly Dictionary<(string Version, bool EnforceQuarantine), ITemplate> _templates = [];
    private readonly Dictionary<string, Task<string>> _packages = new(StringComparer.Ordinal);

    public ITemplate Of(string version, bool enforceQuarantine = true)
    {
        // The base and the next tree are generated side by side and may ask for one version at once.
        lock (_templates)
        {
            return OfLocked(version, enforceQuarantine);
        }
    }

    public ITemplate New(string version, bool enforceQuarantine = true) =>
        new DotnetNewTemplate(ct => PackageOfAsync(version, enforceQuarantine, ct), TemplateVersions.AddsServiceToSolution(version), runner);

    private ITemplate OfLocked(string version, bool enforceQuarantine)
    {
        var key = (version, enforceQuarantine);
        if (!_templates.TryGetValue(key, out var template))
        {
            _templates[key] = template = New(version, enforceQuarantine);
        }

        return template;
    }

    private async Task<string> PackageOfAsync(string version, bool enforceQuarantine, CancellationToken ct)
    {
        if (version == SourcesVersion)
        {
            return SourcesFolder ?? throw new InvalidOperationException($"The solution was generated from the template's sources: set {SourcesVariable} to their folder.");
        }

        if (enforceQuarantine && TemplateVersions.IsPublished(version))
        {
            // ADR-011, sections 3 and 4: enforce cooldown, deprecation, and GHSA checks on every target install.
            // Reproducing an existing solution's base version (enforceQuarantine = false) skips this block so a
            // team stuck on a deprecated release can upgrade off it, while still verifying its SHA-256 below.
            var wait = cooldown();
            var packageId = TemplateVersions.PackageIdOf(version);
            if (await age.WhyTooYoungAsync(packageId, version, wait.Hours, wait.FromManifest, ct) is { } why)
            {
                throw new InvalidOperationException(why);
            }
        }

        // Resolve, verify, and download a published version once per run: parallel hives share the verified file.
        Task<string> pending;
        lock (_packages)
        {
            if (!_packages.TryGetValue(version, out pending!) || pending.IsFaulted || pending.IsCanceled)
            {
                _packages[version] = pending = InstallAsync(version, CancellationToken.None);
            }
        }

        return await pending.WaitAsync(ct);
    }

    private async Task<string> InstallAsync(string version, CancellationToken ct)
    {
        if (TemplateVersions.IsPublished(version))
        {
            var packageId = TemplateVersions.PackageIdOf(version);

#if DEBUG
            // A Debug-only path for a local package: verified against the same release hash as nuget.org.
            if (TemplatePackages.PackageInFolder(TemplatePackages.Folder, packageId, version, TemplateVersions.BridgeIdOf(version)) is { } local)
            {
                return await trust.VerifiedLocalAsync(local, version, ct);
            }
#endif

            // ADR-011, section 2: verify the downloaded nupkg against the release hash in a run-scoped temp folder.
            var packageFolder = Folders.NewTemp("packages");
            return await trust.VerifiedAsync(packageId, version, packageFolder, ct);
        }

        return await tags.FolderOfAsync(version, ct);
    }
}
