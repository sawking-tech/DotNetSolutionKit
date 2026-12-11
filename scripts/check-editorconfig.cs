using System.Text.RegularExpressions;

// Holds template/.editorconfig.template to the root .editorconfig: the same rules and values, offered, not applied.
//   dotnet run scripts/check-editorconfig.cs
//   dotnet run scripts/check-editorconfig.cs -- --test

var root = FindRepoRoot();
if (root is null)
{
    Console.Error.WriteLine("Could not locate repository root (.editorconfig + template/.editorconfig.template).");
    return 2;
}

var sourcePath = Path.Combine(root, ".editorconfig");
var targetPath = Path.Combine(root, "template", ".editorconfig.template");

if (args.Contains("--test"))
    return RunTests(sourcePath, targetPath);

var found = Differences(
    ParseRules(File.ReadAllText(sourcePath)),
    ParseRules(File.ReadAllText(targetPath)));

foreach (var line in found)
    Console.WriteLine(line);

if (found.Count > 0)
{
    Console.WriteLine("template/.editorconfig.template and .editorconfig differ: bring the rules of the two together");
    return 1;
}

Console.WriteLine("template/.editorconfig.template holds the rules of .editorconfig, offered");
return 0;

static Dictionary<(string Section, string Name), string> ParseRules(string text)
{
    var sectionPattern = new Regex(@"^\[(.+)\]\s*$");
    var pairPattern = new Regex(@"^\s*([^=#][^=]*?)\s*=\s*(.+?)\s*$");
    var found = new Dictionary<(string Section, string Name), string>();
    var section = "";

    foreach (var line in text.Split('\n'))
    {
        var header = sectionPattern.Match(line);
        if (header.Success)
        {
            section = header.Groups[1].Value;
            continue;
        }

        var pair = pairPattern.Match(line);
        if (pair.Success)
            found[(section, pair.Groups[1].Value)] = pair.Groups[2].Value;
    }

    return found;
}

static List<string> Differences(
    Dictionary<(string Section, string Name), string> source,
    Dictionary<(string Section, string Name), string> target)
{
    string[] templateOnly = ["template/**.cs"];
    var found = new List<string>();

    foreach (var ((section, name), value) in source)
    {
        if (templateOnly.Any(only => section.StartsWith(only, StringComparison.Ordinal)))
            continue;

        if (!target.TryGetValue((section, name), out var targetValue))
            found.Add($"[{section}] {name} = {value} is missing");
        else if (targetValue != (value == "warning" ? "suggestion" : value))
            found.Add($"[{section}] {name} = {targetValue}, the root says {value}");
    }

    foreach (var ((section, name), value) in target)
    {
        if (!source.ContainsKey((section, name)) || templateOnly.Any(only => section.StartsWith(only, StringComparison.Ordinal)))
            found.Add($"[{section}] {name} = {value} is not in the root");
    }

    return found;
}

static int RunTests(string sourcePath, string targetPath)
{
    AssertEqual(
        new Dictionary<(string, string), string>
        {
            [("", "root")] = "true",
            [("*.cs", "indent_size")] = "4",
            [("*.sln", "charset")] = "utf-8-bom"
        },
        ParseRules("root = true\n\n[*.cs]\nindent_size = 4\n\n[*.sln]\ncharset = utf-8-bom\n"),
        "a section is read to the next");

    AssertEqual(
        new Dictionary<(string, string), string> { [("*.cs", "indent_size")] = "2" },
        ParseRules("# [*.cs]\n[*.cs]\n# indent_size = 4\nindent_size = 2\n"),
        "a comment and a blank line are no rule");

    AssertEqual(
        new Dictionary<(string, string), string> { [("*.cs", "indent_size")] = "4" },
        ParseRules("[*.cs]\n  indent_size   =   4   \n"),
        "a value is read without spaces around it");

    var same = new Dictionary<(string, string), string> { [("*.cs", "indent_size")] = "4" };
    AssertList([], Differences(same, same), "the same rules differ in nothing");

    AssertList([], Differences(
        new() { [("*.cs", "dotnet_diagnostic.IDE0011.severity")] = "warning" },
        new() { [("*.cs", "dotnet_diagnostic.IDE0011.severity")] = "suggestion" }),
        "a warning is the suggestion of a solution");

    AssertList([], Differences(
        new() { [("*.cs", "dotnet_diagnostic.IDE0160.severity")] = "none" },
        new() { [("*.cs", "dotnet_diagnostic.IDE0160.severity")] = "none" }),
        "none is none in both");

    AssertList(["[*.cs] indent_size = 2, the root says 4"], Differences(
        new() { [("*.cs", "indent_size")] = "4" },
        new() { [("*.cs", "indent_size")] = "2" }),
        "a rule with another value is named");

    AssertList(["[*.cs] indent_size = 4 is missing"], Differences(
        new() { [("*.cs", "indent_size")] = "4" },
        new()),
        "a rule the solution lacks is named");

    AssertList(["[*.cs] indent_size = 4 is not in the root"], Differences(
        new(),
        new() { [("*.cs", "indent_size")] = "4" }),
        "a rule the root lacks is named");

    AssertList([], Differences(
        new() { [("template/**.cs", "generated_code")] = "true" },
        new()),
        "the template section stays in the root");

    AssertList([], Differences(
        ParseRules(File.ReadAllText(sourcePath)),
        ParseRules(File.ReadAllText(targetPath))),
        "the two repository files agree");

    Console.WriteLine("all check-editorconfig tests passed");
    return 0;
}

static void AssertEqual(
    Dictionary<(string, string), string> expected,
    Dictionary<(string, string), string> actual,
    string name)
{
    if (expected.Count != actual.Count || expected.Any(kv => !actual.TryGetValue(kv.Key, out var v) || v != kv.Value))
        throw new InvalidOperationException($"Test failed: {name}");
}

static void AssertList(List<string> expected, List<string> actual, string name)
{
    if (!expected.SequenceEqual(actual, StringComparer.Ordinal))
        throw new InvalidOperationException($"Test failed ({name}): expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
}

static string? FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, ".editorconfig"))
            && File.Exists(Path.Combine(dir.FullName, "template", ".editorconfig.template")))
            return dir.FullName;
        dir = dir.Parent;
    }
    return null;
}
