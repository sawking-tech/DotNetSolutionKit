namespace DotsKit.Merging;

/// <summary>
/// How a text file ends, as far as the bytes go: no byte order mark but in a solution file, no spaces or tabs at the
/// ends of lines, one line end at the end. Both merges bring all three sides of a file to it before they merge, so a
/// difference in finish alone - which git would count as a change on every line - conflicts with nothing. Nothing of
/// the content moves: the indentation, the spacing around operators and the line ends of each side stay as they were
/// (<see cref="LineEndings.Of"/>), and a binary file or a solution file is left as it is.
/// It does not lay the code out; that is <see cref="StyleMergeDriver"/>, which lays the template's side out by the
/// team's .editorconfig before the merge.
/// </summary>
internal static class TextFinish
{
    private const string WithBomAndTabs = ".sln";

    public static FileText Of(string path, FileText file)
    {
        if (file.IsBinary || path.EndsWith(WithBomAndTabs, StringComparison.OrdinalIgnoreCase))
        {
            return file;
        }

        return new FileText(LineEndings.Apply(Normalized(LineEndings.ToLf(file.Text)), LineEndings.Of(file.Text)), Bom: false);
    }

    /// <summary>An LF text with no spaces at the ends of its lines and one line end at the end; an empty one stays empty.</summary>
    private static string Normalized(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        var lines = text.Split('\n').Select(line => line.TrimEnd(' ', '\t')).ToList();
        if (lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join('\n', lines) + "\n";
    }
}
