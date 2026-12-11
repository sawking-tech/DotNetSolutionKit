using System.Text.RegularExpressions;

// Checks the links to a section in the documentation:
//   dotnet run scripts/check-doc-anchors.cs

var root = FindRepoRoot();
if (root is null)
{
    Console.Error.WriteLine("Could not locate repository root (site/config.js).");
    return 2;
}

Directory.SetCurrentDirectory(root);

var failed = 0;
var sources = Directory.EnumerateFiles("docs", "*.md", SearchOption.AllDirectories)
    .Append("README.md")
    .Select(p => p.Replace(Path.DirectorySeparatorChar, '/'))
    .OrderBy(p => p, StringComparer.Ordinal);

var headingCache = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
var fencedCode = new Regex("```.*?```", RegexOptions.Singleline);
var mdLink = new Regex(@"\]\(([^)\s#]*)#([^)\s]+)\)");
var schemePrefix = new Regex("^[a-z]+:");

foreach (var source in sources)
{
    var text = fencedCode.Replace(File.ReadAllText(source), "");
    foreach (Match match in mdLink.Matches(text))
    {
        var path = match.Groups[1].Value;
        var section = Uri.UnescapeDataString(match.Groups[2].Value);
        if (schemePrefix.IsMatch(path))
            continue;

        var target = string.IsNullOrEmpty(path)
            ? source
            : Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, path)))
                .Replace(Path.DirectorySeparatorChar, '/');

        if (!target.EndsWith(".md", StringComparison.Ordinal) || !File.Exists(target))
            continue;

        if (source.EndsWith(".ru.md", StringComparison.Ordinal) && !target.EndsWith(".ru.md", StringComparison.Ordinal))
        {
            Console.WriteLine($"{source}: {match.Value} links a section of the English {target}");
            failed = 1;
        }
        else if (!GetHeadings(target).Contains(section))
        {
            Console.WriteLine($"{source}: {match.Value} names no heading of {target}");
            failed = 1;
        }
    }
}

var configText = File.ReadAllText("site/config.js");
var entryPattern = new Regex(@"^\s*\[""([\w-]+)"",\s*""([^""]+)"",\s*\[[^\]]*\],\s*(true|false)\]", RegexOptions.Multiline);
var shelf = new Dictionary<string, List<string>>(StringComparer.Ordinal);
foreach (Match entry in entryPattern.Matches(configText))
{
    var key = entry.Groups[1].Value;
    var docPath = entry.Groups[2].Value;
    var hasTwin = entry.Groups[3].Value == "true";
    var docs = new List<string> { docPath + ".md" };
    if (hasTwin)
        docs.Add(docPath + ".ru.md");
    shelf[key] = docs;
}

var htmlLink = new Regex(@"docs\.html#([\w-]+)(?::([^""'\s<)]+))?");
foreach (var page in new[] { "index.html", "samples.html" })
{
    foreach (Match match in htmlLink.Matches(File.ReadAllText(page)))
    {
        var key = match.Groups[1].Value;
        var section = match.Groups[2].Success ? match.Groups[2].Value : null;
        if (!shelf.TryGetValue(key, out var docs))
        {
            Console.WriteLine($"{page}: {match.Value} names no document of site/config.js");
            failed = 1;
        }
        else if (!string.IsNullOrEmpty(section))
        {
            var decoded = Uri.UnescapeDataString(section);
            foreach (var document in docs)
            {
                if (!GetHeadings(document).Contains(decoded))
                {
                    Console.WriteLine($"{page}: {match.Value} names no heading of {document}");
                    failed = 1;
                }
            }
        }
    }
}

Console.WriteLine(failed == 0 ? "every link to a section names a heading" : "fix the links above");
return failed;

HashSet<string> GetHeadings(string path)
{
    if (headingCache.TryGetValue(path, out var cached))
        return cached;

    var ids = new HashSet<string>(StringComparer.Ordinal);
    var inCode = false;
    var headingPattern = new Regex(@"^#{1,6}\s+(.*)");
    foreach (var line in File.ReadLines(path))
    {
        if (line.StartsWith("```", StringComparison.Ordinal))
            inCode = !inCode;
        if (inCode)
            continue;
        var match = headingPattern.Match(line);
        if (match.Success)
            ids.Add(Slug(match.Groups[1].Value));
    }

    headingCache[path] = ids;
    return ids;
}

static string Slug(string text)
{
    var cleaned = text.Replace("`", "").Trim().ToLowerInvariant();
    cleaned = Regex.Replace(cleaned, @"[^\w\s-]", "").Replace("_", "");
    return Regex.Replace(cleaned, @"\s", "-");
}

static string? FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "site", "config.js")))
            return dir.FullName;
        dir = dir.Parent;
    }
    return null;
}
