using System.Text;
using System.Text.RegularExpressions;

namespace CSharpCodeAnalyst.Importers.Doxygen;

/// <summary>
///     Reads what doxygen does not say about Qt's signals and slots from the text of one function body.
///     <para>
///         doxygen resolves every name a body refers to (REFERENCES_RELATION), including the signal
///         and slot inside <c>connect(...)</c> - even the old <c>SIGNAL(x())</c> / <c>SLOT(y())</c>
///         macro syntax. What it does not record is <em>how</em> the name is used: <c>emit sig()</c>
///         and <c>connect(a, &amp;A::sig, b, &amp;B::slot)</c> both appear as a plain reference to
///         <c>sig</c>, and nothing pairs the signal with its slot. The references carry no line
///         numbers, so the only place left to find that out is the source itself.
///     </para>
///     <para>
///         This scanner is purely textual and deliberately small: it reports names, never resolves
///         them. Resolving stays with <see cref="DoxygenXmlConverter" />, which only accepts a name
///         that doxygen already resolved for the same body - so a wrong guess here can at worst lose
///         an edge, never invent one to an unrelated element.
///     </para>
/// </summary>
internal static class QtSignalSlotScanner
{
    /// <summary><c>connect(</c> / <c>disconnect(</c>, also as <c>QObject::connect(</c>. Not <c>reconnect(</c>.</summary>
    private static readonly Regex ConnectCall = new(@"\b(?<verb>dis)?connect\s*\(", RegexOptions.Compiled);

    /// <summary>
    ///     A pointer to a member, <c>&amp;Sensor::valueChanged</c> or <c>&amp;ns::Outer&lt;T&gt;::slot</c>,
    ///     or the address of a free function, <c>&amp;handler</c>.
    /// </summary>
    private static readonly Regex MemberPointer = new(
        @"&\s*(?<qualifier>(?:[A-Za-z_]\w*\s*(?:<[^<>()]*>)?\s*::\s*)*)(?<name>[A-Za-z_]\w*)", RegexOptions.Compiled);

    /// <summary>The old string-based syntax: <c>SIGNAL(finished())</c>, <c>SLOT(onFinished(int))</c>.</summary>
    private static readonly Regex SignalSlotMacro = new(@"\b(?<macro>SIGNAL|SLOT)\s*\(\s*(?<name>[A-Za-z_]\w*)\s*\(", RegexOptions.Compiled);

    /// <summary>Any name followed by an argument list: a call, and with it <c>emit sig(...)</c>.</summary>
    private static readonly Regex Call = new(@"(?<name>[A-Za-z_]\w*)\s*\(", RegexOptions.Compiled);

    public static BodyFacts Scan(string body)
    {
        var code = BlankCommentsAndLiterals(body);

        var macroRanges = SignalSlotMacro.Matches(code).Select(MacroArgumentRange).ToList();

        var calledNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Call.Matches(code))
        {
            // The "finished(" inside SIGNAL(finished()) is a signature, not a call.
            if (!macroRanges.Any(range => match.Index >= range.Start && match.Index < range.End))
            {
                calledNames.Add(match.Groups["name"].Value);
            }
        }

        var connections = new List<Connection>();
        foreach (Match match in ConnectCall.Matches(code))
        {
            var openParen = match.Index + match.Length - 1;
            var closeParen = FindClosingParenthesis(code, openParen);
            if (closeParen < 0)
            {
                // Unbalanced - better no connection than one read from half a statement.
                continue;
            }

            var arguments = code[(openParen + 1)..closeParen];
            var (outsideBraces, hasBody) = BlankBraceContents(arguments);
            connections.Add(new Connection(match.Groups["verb"].Success, ReadTokens(outsideBraces), hasBody));
        }

        return new BodyFacts(calledNames, connections);
    }

    /// <summary>
    ///     The names a connect call mentions, in source order. Only what stands outside braces counts:
    ///     a lambda's body belongs to the lambda (a nested connect in it is found as a call of its own),
    ///     and its calls are already in <see cref="BodyFacts.CalledNames" />.
    /// </summary>
    private static List<NameToken> ReadTokens(string arguments)
    {
        var tokens = new List<NameToken>();
        foreach (Match match in MemberPointer.Matches(arguments))
        {
            var qualifier = match.Groups["qualifier"].Value;
            tokens.Add(new NameToken(match.Groups["name"].Value, LastQualifierSegment(qualifier), TokenKind.MemberPointer, match.Index));
        }

        foreach (Match match in SignalSlotMacro.Matches(arguments))
        {
            var kind = match.Groups["macro"].Value == "SIGNAL" ? TokenKind.SignalMacro : TokenKind.SlotMacro;
            tokens.Add(new NameToken(match.Groups["name"].Value, null, kind, match.Index));
        }

        tokens.Sort((a, b) => a.Position.CompareTo(b.Position));
        return tokens;
    }

    /// <summary>"ns::Outer&lt;T&gt;::" -> "Outer". Null when the pointer was unqualified.</summary>
    private static string? LastQualifierSegment(string qualifier)
    {
        var segments = qualifier.Split("::", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        var last = segments[^1];
        var templateStart = last.IndexOf('<');
        return (templateStart < 0 ? last : last[..templateStart]).Trim();
    }

    /// <summary>The span of the macro's argument, so the signature inside it is not read as a call.</summary>
    private static (int Start, int End) MacroArgumentRange(Match match)
    {
        return (match.Index, match.Index + match.Length);
    }

    private static int FindClosingParenthesis(string code, int openParen)
    {
        var depth = 0;
        for (var i = openParen; i < code.Length; i++)
        {
            if (code[i] == '(')
            {
                depth++;
            }
            else if (code[i] == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    /// <summary>
    ///     Replaces everything inside braces with spaces (positions are kept). Whether there was a brace
    ///     at all tells whether the connect has a lambda or other inline body as its slot.
    /// </summary>
    private static (string Text, bool HasBraces) BlankBraceContents(string text)
    {
        var builder = new StringBuilder(text);
        var depth = 0;
        var hasBraces = false;
        for (var i = 0; i < builder.Length; i++)
        {
            var c = builder[i];
            if (c == '{')
            {
                depth++;
                hasBraces = true;
            }
            else if (c == '}')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (depth > 0 && c != '\n')
            {
                builder[i] = ' ';
            }
        }

        return (builder.ToString(), hasBraces);
    }

    /// <summary>
    ///     Comments become spaces, and so does the content of string and character literals. A
    ///     commented-out connect must not count, and a "connect(" inside a log message neither. Line
    ///     breaks and positions are kept. Raw string literals are not recognized; one that contains a
    ///     quote would throw the scan of the rest of that body off - an accepted limit for code that
    ///     wires signals and slots.
    /// </summary>
    internal static string BlankCommentsAndLiterals(string code)
    {
        var builder = new StringBuilder(code);
        var i = 0;
        while (i < builder.Length)
        {
            var c = builder[i];
            var next = i + 1 < builder.Length ? builder[i + 1] : '\0';

            if (c == '/' && next == '/')
            {
                while (i < builder.Length && builder[i] != '\n')
                {
                    builder[i++] = ' ';
                }
            }
            else if (c == '/' && next == '*')
            {
                builder[i++] = ' ';
                builder[i++] = ' ';
                while (i < builder.Length && !(builder[i] == '*' && i + 1 < builder.Length && builder[i + 1] == '/'))
                {
                    if (builder[i] != '\n')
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
            else if (c is '"' or '\'')
            {
                var quote = c;
                i++;
                while (i < builder.Length && builder[i] != quote && builder[i] != '\n')
                {
                    if (builder[i] == '\\' && i + 1 < builder.Length)
                    {
                        builder[i++] = ' ';
                    }

                    builder[i++] = ' ';
                }

                i++;
            }
            else
            {
                i++;
            }
        }

        return builder.ToString();
    }

    internal enum TokenKind
    {
        /// <summary><c>&amp;Class::member</c> - a signal or a slot, decided by what it resolves to.</summary>
        MemberPointer,

        /// <summary><c>SIGNAL(name(...))</c></summary>
        SignalMacro,

        /// <summary><c>SLOT(name(...))</c></summary>
        SlotMacro
    }

    /// <param name="Qualifier">The class the member pointer names (last segment), or null.</param>
    internal sealed record NameToken(string Name, string? Qualifier, TokenKind Kind, int Position);

    /// <param name="IsDisconnect">disconnect(...) rather than connect(...).</param>
    /// <param name="Tokens">The member pointers and SIGNAL/SLOT macros it mentions, in source order.</param>
    /// <param name="HasInlineSlot">A lambda (or other braced body) is passed as the slot.</param>
    internal sealed record Connection(bool IsDisconnect, IReadOnlyList<NameToken> Tokens, bool HasInlineSlot);

    /// <param name="CalledNames">Every name used as a call, <c>emit sig()</c> included.</param>
    /// <param name="Connections">Every connect/disconnect call, in source order.</param>
    internal sealed record BodyFacts(IReadOnlySet<string> CalledNames, IReadOnlyList<Connection> Connections)
    {
        /// <summary>Names a connect/disconnect refers to as a signal or slot (not as a call).</summary>
        public bool IsConnected(string name)
        {
            return Connections.Any(c => c.Tokens.Any(t => t.Name == name));
        }
    }
}
