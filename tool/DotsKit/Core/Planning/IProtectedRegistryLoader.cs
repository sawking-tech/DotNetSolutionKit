namespace DotsKit.Core.Planning;

/// <summary>
/// Loads the combined <see cref="ProtectedRegistry"/> (template + team local overrides).
/// Abstracted so planning and upgrade commands can be tested without reading files from disk.
/// </summary>
internal interface IProtectedRegistryLoader
{
    ProtectedRegistry Load(string solutionRoot, string? templateTree);
}

internal sealed class FileSystemProtectedRegistryLoader : IProtectedRegistryLoader
{
    public ProtectedRegistry Load(string solutionRoot, string? templateTree) =>
        ProtectedRegistry.Load(solutionRoot, templateTree);
}
