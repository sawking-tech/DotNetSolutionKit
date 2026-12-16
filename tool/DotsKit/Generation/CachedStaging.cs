using System.Security.Cryptography;
using System.Text;
using DotsKit.Io;

namespace DotsKit.Generation;

/// <summary>
/// The template's output for a manifest, generated once and kept in the temp folder: an upgrade a part at a time
/// asks for the same two outputs at every part, and the generation is most of a part's time. Each call gets a copy
/// of its own, since a plan rewrites the trees it is given. An output older than <see cref="Kept"/> is removed. The
/// cache only saves time: an output it cannot keep or read is generated again.
/// </summary>
internal sealed class CachedStaging(
    IStaging inner,
    string toolVersion,
    Func<string?> sourcesFolder,
    IReleaseAge? age = null,
    Func<Cooldown>? cooldown = null) : IStaging
{
    private static readonly string Folder = Folders.OwnFolder("outputs");

    /// <summary>How long an output is kept: an upgrade's parts come in one sitting, rarely over days.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromDays(2);

    /// <summary>The most the kept outputs take together: over it the oldest go first, so runs cannot fill the disk.</summary>
    internal const long Cap = 1L << 30;

    private const string Tree = "solution";

    /// <summary>Written last into a kept output: one without it is half written, or being removed, and is not read.</summary>
    private const string Complete = "complete";

    private const string Removed = ".removed-";

    private const int KeyLength = 24;

    public async Task<string> BuildAsync(Manifest manifest, bool withSolutionFile, CancellationToken ct, bool enforceQuarantine = true)
    {
        var checkedHere = false;
        if (enforceQuarantine && age is not null && cooldown is not null && TemplateVersions.IsPublished(manifest.Template))
        {
            // ADR-011, sections 3 and 4: a cached output (for instance from reproducing a deprecated base version
            // with enforceQuarantine = false, or from before a GHSA was published) must not bypass quarantine on a
            // subsequent target install.
            var wait = cooldown();
            var packageId = TemplateVersions.PackageIdOf(manifest.Template);
            if (await age.WhyTooYoungAsync(packageId, manifest.Template, wait.Hours, wait.FromManifest, ct) is { } why)
            {
                throw new InvalidOperationException(why);
            }

            checkedHere = true;
        }

        RemoveOld();
        var cached = Path.Combine(Folder, Key(manifest, withSolutionFile, toolVersion + Build, SourcesStamp(manifest)));
        if (TryCopy(cached) is { } copy)
        {
            return copy;
        }

        var built = await inner.BuildAsync(manifest, withSolutionFile, ct, enforceQuarantine && !checkedHere);
        TrimToCap(Folder, Cap, Folders.SizeOf(built));
        Keep(built, cached);
        return built;
    }

    /// <summary>
    /// Removes the oldest kept outputs until what stays, with the incoming one, fits the cap. An output being
    /// written or read meanwhile is spared by the rename, the same way <see cref="RemoveOld"/> spares it.
    /// </summary>
    internal static void TrimToCap(string folder, long cap, long incoming)
    {
        var kept = new DirectoryInfo(folder).EnumerateDirectories()
            .Select(d => (folder: d, size: Folders.SizeOf(d.FullName)))
            .OrderBy(x => x.folder.CreationTimeUtc)
            .ToList();
        var total = kept.Sum(x => x.size) + incoming;
        foreach (var (old, size) in kept)
        {
            if (total <= cap)
            {
                break;
            }

            Remove(old.FullName);
            total -= size;
        }
    }

    /// <summary>
    /// What tells two outputs apart: the tool, the manifest without the upgrade in progress - its parts do not change
    /// what the template gives - whether All.sln is made, and for the template's sources, the state of their files.
    /// </summary>
    public static string Key(Manifest manifest, bool withSolutionFile, string toolVersion, string sourcesStamp)
    {
        var text = string.Join('\n', toolVersion, (manifest with { Upgrade = null }).Serialize(), withSolutionFile, sourcesStamp);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..KeyLength];
    }

    /// <summary>The build of the tool itself: a tool rebuilt under the same version generates afresh.</summary>
    private static string Build => typeof(CachedStaging).Module.ModuleVersionId.ToString("N");

    /// <summary>
    /// The template's sources change under a developer: every file's path, size and last write stand for them, so a
    /// rename, a removal or an older file copied in changes the stamp.
    /// </summary>
    private string SourcesStamp(Manifest manifest)
    {
        if (manifest.Template != TemplateSource.SourcesVersion || sourcesFolder() is not { } folder || !Directory.Exists(folder))
        {
            return "";
        }

        var files = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => $"{Path.GetRelativePath(folder, f.FullName)}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")
            .Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files))));
    }

    /// <summary>A copy of a kept output, or null when there is none whole: never kept, half written, or removed meanwhile.</summary>
    private static string? TryCopy(string cached)
    {
        try
        {
            return File.Exists(Path.Combine(cached, Complete)) ? CopyOf(Path.Combine(cached, Tree)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string CopyOf(string tree)
    {
        var copy = Path.Combine(Folders.NewTemp("staging"), Tree);
        Folders.Copy(tree, copy);
        return copy;
    }

    /// <summary>
    /// Moved in whole and marked complete, so a run that reads the cache never sees half an output. A second writer of
    /// the same key, or a file the system holds, leaves the output uncached.
    /// </summary>
    private static void Keep(string built, string cached)
    {
        var pending = cached + "-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            Folders.Copy(built, Path.Combine(pending, Tree));
            File.WriteAllText(Path.Combine(pending, Complete), "");
            Directory.Move(pending, cached);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(pending);
        }
    }

    /// <summary>An old output is first renamed, so a run reading it fails whole and generates again, then removed.</summary>
    private static void RemoveOld()
    {
        Directory.CreateDirectory(Folder);
        foreach (var old in new DirectoryInfo(Folder).EnumerateDirectories()
            .Where(d => d.Name.Contains(Removed, StringComparison.Ordinal) || DateTime.UtcNow - d.CreationTimeUtc > Kept))
        {
            Remove(old.FullName);
        }
    }

    private static void Remove(string path)
    {
        var doomed = path.Contains(Removed, StringComparison.Ordinal) ? path : path + Removed + Guid.NewGuid().ToString("N")[..8];
        try
        {
            if (doomed != path)
            {
                Directory.Move(path, doomed);
            }

            Directory.Delete(doomed, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
