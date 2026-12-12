using static CSharpCodeAnalyst.Importers.Clangd.Source.CppScanning;

namespace CSharpCodeAnalyst.Importers.Clangd.Source;

/// <summary>
///     Tells from the source whether a function reference calls the function or only names it.
///     <para>
///         clangd-indexer sets <c>RefKind::Call</c> on every reference to a function, including
///         <c>&amp;Worker::run</c> and <c>registerCallback(onEvent)</c>, so the index alone cannot tell
///         a call from a function passed on. The text at the reference can:
///     </para>
///     <list type="table">
///         <item><term><c>run()</c>, <c>onEvent&lt;int&gt;(1)</c>, <c>(onEvent)()</c></term><description>a call</description></item>
///         <item><term><c>&amp;Worker::run</c>, <c>&amp;::onEvent</c>, <c>&amp;Box&lt;int&gt;::put</c></term><description>named: the address is taken</description></item>
///         <item><term><c>f(onEvent)</c>, <c>f(onEvent&lt;int&gt;)</c>, <c>= onEvent;</c></term><description>named: decays to a pointer</description></item>
///         <item><term><c>return onEvent;</c>, <c>c ? f : g</c></term><description>not recognized, treated as a call (conservative)</description></item>
///     </list>
///     <para>
///         Used for every function reference (named ones become <c>Uses [IsMethodGroup]</c>) and by the Qt
///         step, to tell a slot pointer in <c>connect(...)</c> from a receiver getter call like <c>getDisplay()</c>.
///     </para>
/// </summary>
internal static class FunctionReferenceClassifier
{
    /// <summary>
    ///     Returns <c>true</c> when the identifier at 0-based (<paramref name="line" />,
    ///     <paramref name="column" />) is NOT a direct call (i.e. not followed by <c>(</c>, after
    ///     skipping optional template arguments). This separates <c>&amp;Display::showValue</c> from a
    ///     receiver getter call like <c>getDisplay()</c> inside <c>connect(...)</c>.
    /// </summary>
    public static bool IsNonCallReferenceAt(SourceText source, int line, int column)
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
    ///     Returns <c>true</c> when the identifier <paramref name="name" /> at the 0-based position names
    ///     a function without calling it: its address is taken (<c>&amp;Worker::run</c>, <c>&amp;::onEvent</c>,
    ///     <c>&amp;Box&lt;int&gt;::put</c>) or it decays to a pointer as an argument or initializer
    ///     (<c>registerCallback(onEvent)</c>). The identifier at the position must be <paramref name="name" />,
    ///     which rules out references that clangd places on an operator token or an implicit call.
    /// </summary>
    public static bool IsFunctionReferenceWithoutCallAt(SourceText source, int line, int column, string name)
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
}
