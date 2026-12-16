using System.Text;
using DotsKit.Io;

namespace DotsKit;

/// <summary>
/// Reads and persists the solution's <see cref="Manifest"/> (<c>.dotskit/manifest.json</c>).
/// </summary>
internal interface IManifestStore
{
    Manifest? Load(string root);

    void Save(string root, Manifest manifest);
}

internal sealed class FileSystemManifestStore : IManifestStore
{
    public Manifest? Load(string root) => Manifest.Load(root);

    public void Save(string root, Manifest manifest)
    {
        var path = Path.Combine(root, Layout.ManifestPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Folders.WriteWhole(path, Encoding.UTF8.GetBytes(manifest.Serialize()));
    }
}
