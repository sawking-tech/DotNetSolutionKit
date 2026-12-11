using System.Text.Json;

// Checks the metadata keys of the JSON files of a generated solution (ADR-006).
//   dotnet run scripts/check-json-metadata.cs -- <solution>

const string MetadataPrefix = "_";
const string CommentPrefix = "_comment_";
HashSet<string> ignoredFolders = ["bin", "obj", ".git", "node_modules", ".dotskit"];

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: check-json-metadata.cs <solution>");
    return 2;
}

var root = Path.GetFullPath(args[0]);
var findings = new List<string>();

foreach (var path in CollectJsonFiles(root).OrderBy(p => p, StringComparer.Ordinal))
{
    JsonDocument doc;
    try
    {
        var bytes = File.ReadAllBytes(path);
        doc = JsonDocument.Parse(bytes);
    }
    catch (JsonException)
    {
        continue; // not JSON this check reads, as a launch profile with comments
    }

    using (doc)
    {
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            var rel = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            CheckObject(doc.RootElement, rel, findings);
        }
    }
}

foreach (var finding in findings)
    Console.WriteLine(finding);

return findings.Count > 0 ? 1 : 0;

IEnumerable<string> CollectJsonFiles(string dir)
{
    foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        yield return file;

    foreach (var sub in Directory.EnumerateDirectories(dir))
    {
        var name = Path.GetFileName(sub);
        if (ignoredFolders.Contains(name))
            continue;
        foreach (var file in CollectJsonFiles(sub))
            yield return file;
    }
}

static bool IsEmpty(JsonElement value) =>
    (value.ValueKind == JsonValueKind.String && value.GetString() == "")
    || (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0);

static void CheckObject(JsonElement obj, string where, List<string> findings)
{
    foreach (var prop in obj.EnumerateObject())
    {
        var key = prop.Name;
        if (key.StartsWith(CommentPrefix, StringComparison.Ordinal))
        {
            var target = key[CommentPrefix.Length..];
            if (!obj.TryGetProperty(target, out _))
                findings.Add($"{where}: {key} has no field {target}; a note on a topic is _note_{target}");
        }

        if (key.StartsWith(MetadataPrefix, StringComparison.Ordinal))
            continue;

        if (IsEmpty(prop.Value) && !obj.TryGetProperty(CommentPrefix + key, out _))
            findings.Add($"{where}: {key} is empty and has no {CommentPrefix}{key}");

        if (prop.Value.ValueKind == JsonValueKind.Object)
            CheckObject(prop.Value, $"{where}.{key}", findings);
    }
}
