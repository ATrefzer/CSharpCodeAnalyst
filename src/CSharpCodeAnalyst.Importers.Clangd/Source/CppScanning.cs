namespace CSharpCodeAnalyst.Importers.Clangd.Source;

/// <summary>
///     Primitives for walking masked C++ text (<see cref="SourceText.MaskedText" />) by hand: whitespace,
///     identifiers, template argument lists and a lone <c>:</c>. They carry no meaning of their own - what a
///     construct means is decided by their callers. All work on character offsets; the forward and backward
///     variants return or leave the index on the first character they did not consume.
/// </summary>
internal static class CppScanning
{
    public static void SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }
    }

    /// <summary>Like <see cref="SkipWhitespace(string, ref int)" />, counting the line breaks it passes.</summary>
    public static void SkipWhitespace(string text, ref int index, ref int line)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            if (text[index] == '\n')
            {
                line++;
            }

            index++;
        }
    }

    public static void SkipWhitespaceBackwards(string text, ref int index)
    {
        while (index >= 0 && char.IsWhiteSpace(text[index]))
        {
            index--;
        }
    }

    /// <summary>
    ///     From an opening '&lt;' to just after its matching '&gt;'; -1 if unbalanced or if a <c>;</c>,
    ///     <c>{</c> or <c>}</c> comes first, which means it was a less-than rather than template arguments.
    /// </summary>
    public static int SkipBalancedAngles(string text, int openAngle)
    {
        var depth = 0;
        for (var i = openAngle; i < text.Length; i++)
        {
            if (text[i] == '<')
            {
                depth++;
            }
            else if (text[i] == '>')
            {
                depth--;
                if (depth == 0)
                {
                    return i + 1;
                }
            }
            else if (text[i] is ';' or '{' or '}')
            {
                // Not a template argument list (likely a less-than comparison).
                return -1;
            }
        }

        return -1;
    }

    /// <summary>From a closing '&gt;' back to before its matching '&lt;'; -1 if unbalanced.</summary>
    public static int SkipBalancedAnglesBackwards(string text, int closeAngle)
    {
        var depth = 0;
        for (var i = closeAngle; i >= 0; i--)
        {
            if (text[i] == '>')
            {
                depth++;
            }
            else if (text[i] == '<')
            {
                depth--;
                if (depth == 0)
                {
                    return i - 1;
                }
            }
        }

        return -1;
    }

    /// <summary>
    ///     Skips whitespace and one <c>:</c> that is not part of <c>::</c>, as after an access specifier
    ///     (<c>public:</c>). Leaves <paramref name="index" /> and <paramref name="line" /> unchanged if there is none.
    /// </summary>
    public static bool TrySkipSingleColon(string text, ref int index, ref int line)
    {
        var pos = index;
        var currentLine = line;
        SkipWhitespace(text, ref pos, ref currentLine);
        if (pos < text.Length && text[pos] == ':' && (pos + 1 >= text.Length || text[pos + 1] != ':'))
        {
            index = pos + 1;
            line = currentLine;
            return true;
        }

        return false;
    }

    public static bool IsIdentifierStart(char ch)
    {
        return char.IsAsciiLetter(ch) || ch == '_';
    }

    public static bool IsIdentifierPart(char ch)
    {
        return char.IsAsciiLetterOrDigit(ch) || ch == '_';
    }
}
