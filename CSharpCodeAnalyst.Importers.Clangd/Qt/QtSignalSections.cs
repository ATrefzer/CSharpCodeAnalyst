using CSharpCodeAnalyst.Importers.Clangd.Source;
using static CSharpCodeAnalyst.Importers.Clangd.Source.CppScanning;

namespace CSharpCodeAnalyst.Importers.Clangd.Qt;

/// <summary>
///     Finds the Qt signal declarations in a header.
///     <para>
///         Qt's headers define <c>signals</c> as <c>public</c> and <c>Q_SIGNAL</c> as nothing, so after
///         preprocessing - which is all clangd-indexer sees - a signal is an ordinary member function.
///         The index has no trace of it. The header text still has, so this scans it for the lines that
///         lie in a <c>signals:</c> / <c>Q_SIGNALS:</c> section or carry <c>Q_SIGNAL</c>; the converter then
///         turns the members declared on those lines into Events.
///     </para>
/// </summary>
internal static class QtSignalSections
{
    /// <summary>
    ///     Returns the set of 0-based line numbers in <paramref name="source" /> that belong to a
    ///     Qt <c>signals:</c> / <c>Q_SIGNALS:</c> access section or carry a <c>Q_SIGNAL</c> prefix.
    ///     Tracks brace depth so nested structs/classes or inline bodies do not leak signal state.
    /// </summary>
    public static HashSet<int> FindSignalLines(string source)
    {
        var masked = SourceText.MaskCommentsAndLiterals(source);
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

    private static void SetCurrentScope(Stack<bool> scopeStack, bool value)
    {
        scopeStack.Pop();
        scopeStack.Push(value);
    }
}
