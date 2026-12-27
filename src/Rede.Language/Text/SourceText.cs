namespace Rede.Language.Text;

/// <summary>A half-open range of UTF-16 character offsets: [Start, End).</summary>
public readonly record struct TextSpan(int Start, int Length)
{
    public int End => Start + Length;

    public static TextSpan FromBounds(int start, int end) => new(start, end - start);

    public override string ToString() => $"[{Start}..{End})";
}

/// <summary>A 0-based line and column. Display code adds 1.</summary>
public readonly record struct LinePosition(int Line, int Column);

/// <summary>A span within a specific source document.</summary>
public sealed record SourceLocation(SourceText Source, TextSpan Span)
{
    public string Path => Source.Path;
    public LinePosition Start => Source.GetLinePosition(Span.Start);
    public LinePosition End => Source.GetLinePosition(Span.End);

    /// <summary>Formats as <c>path(line,column)</c> with 1-based numbers.</summary>
    public override string ToString() => $"{Path}({Start.Line + 1},{Start.Column + 1})";
}

/// <summary>
/// Immutable source text with its path and a line map, so any offset can be turned into a line and column.
/// Recognizes <c>\n</c>, <c>\r\n</c> and <c>\r</c> line endings.
/// </summary>
public sealed class SourceText
{
    private readonly int[] _lineStarts;

    private SourceText(string text, string path)
    {
        Text = text;
        Path = path;
        _lineStarts = ComputeLineStarts(text);
    }

    public static SourceText From(string text, string path = "<memory>")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);
        return new SourceText(text, path);
    }

    /// <summary>The document path as shown in diagnostics (not necessarily a real file).</summary>
    public string Path { get; }

    public string Text { get; }

    public int Length => Text.Length;

    public char this[int index] => Text[index];

    public int LineCount => _lineStarts.Length;

    public string ToString(TextSpan span) => Text.Substring(span.Start, span.Length);

    public override string ToString() => Text;

    public LinePosition GetLinePosition(int position)
    {
        position = Math.Clamp(position, 0, Text.Length);
        var index = Array.BinarySearch(_lineStarts, position);
        var line = index >= 0 ? index : ~index - 1;
        return new LinePosition(line, position - _lineStarts[line]);
    }

    private static int[] ComputeLineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '\r':
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    starts.Add(i + 1);
                    break;
                case '\n':
                    starts.Add(i + 1);
                    break;
            }
        }

        return [.. starts];
    }
}
