using System.Text;

namespace CSharpCodeAnalyst.Importers.Clangd;

/// <summary>
///     Minimal source-text helper used by <see cref="ClangdYamlConverter" /> for Qt signals and slots
///     when the C++ source files are readable on disk.
///     <para>
///         Unlike a regex-based parser, this class never resolves or guesses symbol names: Clang
///         already resolved every symbol ID and exact (line, column) position in the YAML index.
///         This helper only answers two structural questions that Clang's preprocessor erases:
///     </para>
///     <list type="number">
///         <item>
///             Which lines of a header fall inside a <c>signals:</c> / <c>Q_SIGNALS:</c> section
///             (or carry <c>Q_SIGNAL</c>), because Qt's preprocessor expands <c>signals</c> to
///             <c>public</c>.
///         </item>
///         <item>
///             Where the top-level arguments of a <c>QObject::connect(...)</c> or
///             <c>QObject::disconnect(...)</c> call start and end (excluding comments, string
///             literals and <c>{ ... }</c> lambda bodies), and whether a reference at a given
///             position is a member pointer rather than a direct function call like
///             <c>getDisplay()</c>.
///         </item>
///     </list>
/// </summary>
internal static class QtSourceScanner
{
    /// <summary>
    ///     Returns the set of 0-based line numbers in <paramref name="source" /> that belong to a
    ///     Qt <c>signals:</c> / <c>Q_SIGNALS:</c> access section or carry a <c>Q_SIGNAL</c> prefix.
    ///     Tracks brace depth so nested structs/classes or inline bodies do not leak signal state.
    /// </summary>
    public static HashSet<int> FindSignalLines(string source)
    {
        var masked = MaskCommentsAndLiterals(source);
        var signalLines = new HashSet<int>();
        var scopeStack = new Stack<bool>();
        scopeStack.Push(false);

        var line = 0;
        var inSingleDeclSignal = false;
        var i = 0;

        while (i < masked.Length)
        {
            var ch = masked[i];
            if (ch == '\n')
            {
                line++;
                i++;
                continue;
            }

            if (ch == '{')
            {
                scopeStack.Push(false);
                inSingleDeclSignal = false;
                i++;
                continue;
            }

            if (ch == '}')
            {
                if (scopeStack.Count > 1)
                {
                    scopeStack.Pop();
                }

                inSingleDeclSignal = false;
                i++;
                continue;
            }

            if (IsIdentifierStart(ch))
            {
                var start = i;
                while (i < masked.Length && IsIdentifierPart(masked[i]))
                {
                    i++;
                }

                var word = masked.AsSpan(start, i - start);

                if (word.SequenceEqual("signals") || word.SequenceEqual("Q_SIGNALS"))
                {
                    if (TrySkipSingleColon(masked, ref i, ref line))
                    {
                        SetCurrentScope(scopeStack, true);
                        inSingleDeclSignal = false;
                        continue;
                    }
                }
                else if (word.SequenceEqual("Q_SIGNAL"))
                {
                    // Single-method Qt annotation: "Q_SIGNAL void valueChanged();" (may span lines).
                    inSingleDeclSignal = true;
                    signalLines.Add(line);
                    continue;
                }
                else if (word.SequenceEqual("public") || word.SequenceEqual("protected") || word.SequenceEqual("private"))
                {
                    var lookahead = i;
                    var lookaheadLine = line;
                    SkipWhitespace(masked, ref lookahead, ref lookaheadLine);

                    // Handle "public slots:", "private Q_SLOTS:", etc.
                    if (lookahead < masked.Length && IsIdentifierStart(masked[lookahead]))
                    {
                        var nextStart = lookahead;
                        while (lookahead < masked.Length && IsIdentifierPart(masked[lookahead]))
                        {
                            lookahead++;
                        }

                        var nextWord = masked.AsSpan(nextStart, lookahead - nextStart);
                        if (nextWord.SequenceEqual("slots") || nextWord.SequenceEqual("Q_SLOTS"))
                        {
                            if (TrySkipSingleColon(masked, ref lookahead, ref lookaheadLine))
                            {
                                i = lookahead;
                                line = lookaheadLine;
                                SetCurrentScope(scopeStack, false);
                                inSingleDeclSignal = false;
                                continue;
                            }
                        }
                    }
                    else if (TrySkipSingleColon(masked, ref lookahead, ref lookaheadLine))
                    {
                        i = lookahead;
                        line = lookaheadLine;
                        SetCurrentScope(scopeStack, false);
                        inSingleDeclSignal = false;
                        continue;
                    }
                }

                if (scopeStack.Peek() || inSingleDeclSignal)
                {
                    signalLines.Add(line);
                }

                continue;
            }

            if (ch == ';')
            {
                inSingleDeclSignal = false;
            }

            i++;
        }

        return signalLines;
    }

    /// <summary>
    ///     Parses the argument list of a <c>connect(...)</c> or <c>disconnect(...)</c> call whose
    ///     identifier starts at the 0-based (<paramref name="line" />, <paramref name="column" />)
    ///     position in <paramref name="maskedSource" />.
    ///     <para>
    ///         Each returned <see cref="ArgumentSpan" /> covers one top-level comma-separated argument
    ///         with any <c>{ ... }</c> lambda/brace bodies excluded from its active ranges.
    ///     </para>
    /// </summary>
    public static IReadOnlyList<ArgumentSpan>? ParseConnectArguments(SourceIndex source, int line, int column)
    {
        var startOffset = source.GetOffset(line, column);
        if (startOffset < 0)
        {
            return null;
        }

        var text = source.MaskedText;

        // Advance past the "connect" / "disconnect" identifier and optional template args (<...>).
        var pos = startOffset;
        while (pos < text.Length && IsIdentifierPart(text[pos]))
        {
            pos++;
        }

        SkipWhitespace(text, ref pos);
        if (pos < text.Length && text[pos] == '<')
        {
            pos = SkipBalancedAngles(text, pos);
            if (pos < 0)
            {
                return null;
            }

            SkipWhitespace(text, ref pos);
        }

        if (pos >= text.Length || text[pos] != '(')
        {
            return null;
        }

        var openParen = pos;
        var args = new List<ArgumentSpan>();
        var currentRanges = new List<(int Start, int End)>();

        var parenDepth = 0;
        var braceDepth = 0;
        var angleDepth = 0;
        var segmentStart = openParen + 1;

        for (var i = openParen; i < text.Length; i++)
        {
            var ch = text[i];

            if (ch == '(')
            {
                parenDepth++;
            }
            else if (ch == ')')
            {
                parenDepth--;
                if (parenDepth == 0)
                {
                    if (braceDepth == 0 && i > segmentStart)
                    {
                        currentRanges.Add((segmentStart, i));
                    }

                    args.Add(new ArgumentSpan(currentRanges));
                    return args;
                }
            }
            else if (ch == '{')
            {
                if (braceDepth == 0 && i > segmentStart)
                {
                    currentRanges.Add((segmentStart, i));
                }

                braceDepth++;
            }
            else if (ch == '}')
            {
                if (braceDepth > 0)
                {
                    braceDepth--;
                    if (braceDepth == 0)
                    {
                        segmentStart = i + 1;
                    }
                }
            }
            else if (braceDepth == 0 && parenDepth == 1)
            {
                if (ch == '<')
                {
                    angleDepth++;
                }
                else if (ch == '>' && angleDepth > 0)
                {
                    angleDepth--;
                }
                else if (ch == ',' && angleDepth == 0)
                {
                    if (i > segmentStart)
                    {
                        currentRanges.Add((segmentStart, i));
                    }

                    args.Add(new ArgumentSpan(currentRanges));
                    currentRanges = [];
                    segmentStart = i + 1;
                }
            }
        }

        // Unbalanced parentheses - ignore rather than guess.
        return null;
    }

    /// <summary>
    ///     Returns <c>true</c> when the identifier at 0-based (<paramref name="line" />,
    ///     <paramref name="column" />) is NOT a direct call (i.e. not followed by <c>(</c>, after
    ///     skipping optional template arguments). This separates <c>&amp;Display::showValue</c> from a
    ///     receiver getter call like <c>getDisplay()</c> inside <c>connect(...)</c>.
    /// </summary>
    public static bool IsNonCallReferenceAt(SourceIndex source, int line, int column)
    {
        var offset = source.GetOffset(line, column);
        if (offset < 0)
        {
            return false;
        }

        var text = source.MaskedText;
        var pos = offset;
        while (pos < text.Length && IsIdentifierPart(text[pos]))
        {
            pos++;
        }

        SkipWhitespace(text, ref pos);
        if (pos < text.Length && text[pos] == '<')
        {
            var afterAngles = SkipBalancedAngles(text, pos);
            if (afterAngles >= 0)
            {
                pos = afterAngles;
                SkipWhitespace(text, ref pos);
            }
        }

        return pos >= text.Length || text[pos] != '(';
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

    private static void SetCurrentScope(Stack<bool> scopeStack, bool value)
    {
        scopeStack.Pop();
        scopeStack.Push(value);
    }

    /// <summary>
    ///     Returns <c>true</c> when the identifier <paramref name="name" /> at the 0-based position names
    ///     a function without calling it: its address is taken (<c>&amp;Worker::run</c>, <c>&amp;::onEvent</c>,
    ///     <c>&amp;Box&lt;int&gt;::put</c>) or it decays to a pointer as an argument or initializer
    ///     (<c>registerCallback(onEvent)</c>). The identifier at the position must be <paramref name="name" />,
    ///     which rules out references that clangd places on an operator token or an implicit call.
    /// </summary>
    public static bool IsFunctionReferenceWithoutCallAt(SourceIndex source, int line, int column, string name)
    {
        var offset = source.GetOffset(line, column);
        var text = source.MaskedText;
        if (offset < 0 || offset + name.Length > text.Length ||
            string.CompareOrdinal(text, offset, name, 0, name.Length) != 0 ||
            (offset + name.Length < text.Length && IsIdentifierPart(text[offset + name.Length])) ||
            (offset > 0 && IsIdentifierPart(text[offset - 1])))
        {
            return false;
        }

        if (!IsNonCallReferenceAt(source, line, column))
        {
            return false;
        }

        // What follows the name, after optional template arguments ("onEvent<int>").
        var after = offset + name.Length;
        SkipWhitespace(text, ref after);
        if (after < text.Length && text[after] == '<')
        {
            var afterAngles = SkipBalancedAngles(text, after);
            if (afterAngles >= 0)
            {
                after = afterAngles;
                SkipWhitespace(text, ref after);
            }
        }

        // A parenthesized name that is called right away is a call: "(onEvent)()", "(&onEvent)()".
        // C++ code writes "(std::max)(a, b)" to keep a function-like macro or ADL out.
        if (after < text.Length && text[after] == ')')
        {
            var next = after + 1;
            SkipWhitespace(text, ref next);
            if (next < text.Length && text[next] == '(')
            {
                return false;
            }
        }

        // Walk back over the qualifier ("Worker::", "Box<int>::", "::") to what precedes the name.
        var pos = offset - 1;
        SkipWhitespaceBackwards(text, ref pos);
        while (pos >= 1 && text[pos] == ':' && text[pos - 1] == ':')
        {
            pos -= 2;
            SkipWhitespaceBackwards(text, ref pos);
            if (pos >= 0 && text[pos] == '>')
            {
                pos = SkipBalancedAnglesBackwards(text, pos);
                SkipWhitespaceBackwards(text, ref pos);
            }

            while (pos >= 0 && IsIdentifierPart(text[pos]))
            {
                pos--;
            }

            SkipWhitespaceBackwards(text, ref pos);
        }

        if (pos >= 0 && text[pos] == '&')
        {
            // "&&" is a logical and (or an rvalue reference), not the address-of operator.
            return pos == 0 || text[pos - 1] != '&';
        }

        // Decay without "&": the name is a whole argument or initializer, as in "f(onEvent)" or "= onEvent;".
        var followedByEnd = after < text.Length && text[after] is ',' or ')' or ';' or '}';
        var precededByStart = pos >= 0 && text[pos] is '(' or ',' or '=' or '{';
        return followedByEnd && precededByStart;
    }

    private static void SkipWhitespaceBackwards(string text, ref int index)
    {
        while (index >= 0 && char.IsWhiteSpace(text[index]))
        {
            index--;
        }
    }

    /// <summary>From a closing '&gt;' back to before its matching '&lt;'; -1 if unbalanced.</summary>
    private static int SkipBalancedAnglesBackwards(string text, int closeAngle)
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

    private static bool TrySkipSingleColon(string text, ref int index, ref int line)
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

    private static int SkipBalancedAngles(string text, int openAngle)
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

    private static void SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }
    }

    private static void SkipWhitespace(string text, ref int index, ref int line)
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

    private static bool IsIdentifierStart(char ch)
    {
        return char.IsAsciiLetter(ch) || ch == '_';
    }

    private static bool IsIdentifierPart(char ch)
    {
        return char.IsAsciiLetterOrDigit(ch) || ch == '_';
    }

    /// <summary>
    ///     A cached source file with comments/literals masked and an O(1) line-start table for
    ///     converting 0-based (line, column) coordinates from clangd into character offsets.
    /// </summary>
    internal sealed class SourceIndex
    {
        private readonly int[] _lineStarts;

        public SourceIndex(string rawSource)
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

        public string MaskedText { get; }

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
    }

    /// <summary>
    ///     One top-level argument of a <c>connect</c>/<c>disconnect</c> call, represented as active
    ///     character ranges (excluding any <c>{ ... }</c> brace bodies).
    /// </summary>
    internal sealed class ArgumentSpan(IReadOnlyList<(int Start, int End)> ranges)
    {
        public bool ContainsOffset(int offset)
        {
            foreach (var (start, end) in ranges)
            {
                if (offset >= start && offset < end)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
