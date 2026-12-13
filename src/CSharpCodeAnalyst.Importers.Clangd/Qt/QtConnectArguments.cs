using CSharpCodeAnalyst.Importers.Clangd.Source;
using static CSharpCodeAnalyst.Importers.Clangd.Source.CppScanning;

namespace CSharpCodeAnalyst.Importers.Clangd.Qt;

/// <summary>
///     Splits a <c>QObject::connect(...)</c> or <c>QObject::disconnect(...)</c> call into its arguments.
///     <para>
///         clangd-indexer reports the call and every member pointer inside it (<c>&amp;Sensor::valueChanged</c>,
///         <c>&amp;Display::showValue</c>) as separate references with exact positions, but not which argument
///         each one is - and that decides the meaning: the second argument is the signal, the fourth the slot
///         or the forwarded signal. This finds where each top-level argument starts and ends, so the converter
///         can place each reference. Symbols are never resolved here; clangd already did that.
///     </para>
///     <para>
///         A lambda body (<c>{ ... }</c>) is cut out of its argument: the calls inside it are genuine calls
///         of the lambda, not the slot.
///     </para>
/// </summary>
internal static class QtConnectArguments
{
    /// <summary>
    ///     Parses the argument list of a <c>connect(...)</c> or <c>disconnect(...)</c> call whose
    ///     identifier starts at the 0-based (<paramref name="line" />, <paramref name="column" />)
    ///     position in <paramref name="source" />.
    ///     <para>
    ///         Each returned <see cref="ArgumentSpan" /> covers one top-level comma-separated argument
    ///         with any <c>{ ... }</c> lambda/brace bodies excluded from its active ranges.
    ///     </para>
    /// </summary>
    public static IReadOnlyList<ArgumentSpan>? Parse(SourceText source, int line, int column)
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
