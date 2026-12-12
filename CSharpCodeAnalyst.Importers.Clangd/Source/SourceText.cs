using System.Text;

namespace CSharpCodeAnalyst.Importers.Clangd.Source;

/// <summary>
///     A C++ source file prepared for lookups at the positions clangd reports.
///     <para>
///         clangd-indexer resolves every symbol and records where each reference stands, as a 0-based
///         (line, column). It does not record what the text around a reference looks like - whether a
///         function name is followed by <c>(</c>, or which argument of a call it sits in. Answering that
///         means looking at the text, and this class makes the text safe to look at: comments and
///         string/character literals are blanked out (a <c>"connect("</c> in a string is no call), with
///         every character kept in place so clangd's positions stay valid, and a line-start table turns
///         (line, column) into an offset.
///     </para>
///     <para>
///         Columns are UTF-16 code units in clangd and in .NET strings alike, so no conversion is needed.
///         Nothing here knows about Qt; <see cref="CppScanning" /> holds the primitives to walk the text.
///     </para>
/// </summary>
internal sealed class SourceText
{
    private readonly int[] _lineStarts;

    public SourceText(string rawSource)
    {
        MaskedText = MaskCommentsAndLiterals(rawSource);

        var starts = new List<int> { 0 };
        for (var i = 0; i < MaskedText.Length; i++)
        {
            if (MaskedText[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        _lineStarts = starts.ToArray();
    }

    /// <summary>The source with comments and literals replaced by spaces; same length, same line breaks.</summary>
    public string MaskedText { get; }

    /// <summary>The character offset of a 0-based (line, column), or -1 if it lies outside the text or past the line's end.</summary>
    public int GetOffset(int zeroBasedLine, int zeroBasedColumn)
    {
        if (zeroBasedLine < 0 || zeroBasedLine >= _lineStarts.Length || zeroBasedColumn < 0)
        {
            return -1;
        }

        var lineStart = _lineStarts[zeroBasedLine];
        var lineEnd = zeroBasedLine + 1 < _lineStarts.Length ? _lineStarts[zeroBasedLine + 1] : MaskedText.Length;
        var offset = lineStart + zeroBasedColumn;
        return offset < lineEnd ? offset : -1;
    }

    /// <summary>
    ///     Replaces comments and string/character literals with spaces while preserving line breaks
    ///     and exact character offsets so 0-based (line, column) positions from clangd stay valid.
    /// </summary>
    internal static string MaskCommentsAndLiterals(string code)
    {
        var builder = new StringBuilder(code);
        var i = 0;

        while (i < builder.Length)
        {
            var ch = builder[i];
            var next = i + 1 < builder.Length ? builder[i + 1] : '\0';

            if (ch == '/' && next == '/')
            {
                while (i < builder.Length && builder[i] != '\n')
                {
                    if (builder[i] != '\r')
                    {
                        builder[i] = ' ';
                    }

                    i++;
                }
            }
            else if (ch == '/' && next == '*')
            {
                builder[i++] = ' ';
                builder[i++] = ' ';
                while (i < builder.Length && !(builder[i] == '*' && i + 1 < builder.Length && builder[i + 1] == '/'))
                {
                    if (builder[i] is not ('\n' or '\r'))
                    {
                        builder[i] = ' ';
                    }

                    i++;
                }

                for (var end = 0; end < 2 && i < builder.Length; end++)
                {
                    builder[i++] = ' ';
                }
            }
            else if (ch is '"' or '\'')
            {
                var quote = ch;
                builder[i++] = ' ';
                while (i < builder.Length && builder[i] != quote && builder[i] != '\n')
                {
                    if (builder[i] == '\\' && i + 1 < builder.Length)
                    {
                        builder[i++] = ' ';
                    }

                    if (i < builder.Length && builder[i] is not ('\n' or '\r'))
                    {
                        builder[i] = ' ';
                    }

                    i++;
                }

                if (i < builder.Length && builder[i] == quote)
                {
                    builder[i++] = ' ';
                }
            }
            else
            {
                i++;
            }
        }

        return builder.ToString();
    }
}
