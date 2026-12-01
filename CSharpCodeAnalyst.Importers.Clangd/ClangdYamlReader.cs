namespace CSharpCodeAnalyst.Importers.Clangd;

/// <summary>
///     Streaming line-by-line reader for the YAML format written by
///     <c>clangd-indexer --format=yaml</c>.
///     <para>
///         A real C++ repository easily produces a 1 GB YAML index because clangd indexes every
///         included system and third-party header alongside the project's own code. Loading that into
///         a DOM parser would exhaust memory, while the format itself is machine-generated and flat
///         (<c>--- !Symbol</c>, <c>--- !Refs</c>, <c>--- !Relations</c>). Reading it line by line keeps
///         memory flat and adds zero third-party dependencies.
///     </para>
/// </summary>
internal static class ClangdYamlReader
{
    /// <summary>
    ///     Pass 1: reads every <c>!Symbol</c> and <c>!Relations</c> document from <paramref name="reader" />
    ///     and skips <c>!Refs</c> blocks without parsing them.
    /// </summary>
    public static void ReadSymbolsAndRelations(TextReader reader, Action<ClangdSymbolRecord> onSymbol,
        Action<ClangdRelationRecord> onRelation, CancellationToken cancellationToken = default)
    {
        var line = reader.ReadLine();
        while (line is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (line == "--- !Symbol")
            {
                line = ReadSymbol(reader, out var symbol);
                if (symbol is not null)
                {
                    onSymbol(symbol);
                }
            }
            else if (line == "--- !Relations")
            {
                line = ReadRelation(reader, out var relation);
                if (relation is not null)
                {
                    onRelation(relation);
                }
            }
            else
            {
                line = reader.ReadLine();
            }
        }
    }

    /// <summary>
    ///     Pass 2: reads every <c>!Refs</c> document from <paramref name="reader" /> and skips all other
    ///     blocks. <paramref name="isTargetWanted" /> is checked right after reading the block's
    ///     <c>ID</c>, so references to external/system symbols are skipped without allocating or parsing
    ///     their reference lists.
    /// </summary>
    public static void ReadReferences(TextReader reader, Func<string, bool> isTargetWanted,
        Action<string, ClangdRefRecord> onReference, Action? onSkippedBlock = null,
        CancellationToken cancellationToken = default)
    {
        var line = reader.ReadLine();
        while (line is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (line == "--- !Refs")
            {
                line = ReadRefsBlock(reader, isTargetWanted, onReference, onSkippedBlock);
            }
            else
            {
                line = reader.ReadLine();
            }
        }
    }

    private static string? ReadSymbol(TextReader reader, out ClangdSymbolRecord? record)
    {
        string? id = null;
        var name = string.Empty;
        var scope = string.Empty;
        var kind = string.Empty;
        var templateArgs = string.Empty;

        ClangdLocation? canonicalDecl = null;
        ClangdLocation? definition = null;

        var section = SymbolSection.Root;
        var subSection = LocationSubSection.None;

        string? declUri = null;
        int declLine = 0;
        int declCol = 0;

        string? defUri = null;
        int defLine = 0;
        int defCol = 0;

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (IsDocumentBoundary(line))
            {
                break;
            }

            if (line.Length == 0)
            {
                continue;
            }

            var indent = CountLeadingSpaces(line);
            if (!TrySplitKeyValue(line.AsSpan(indent), out var key, out var value))
            {
                continue;
            }

            if (indent == 0)
            {
                subSection = LocationSubSection.None;
                switch (key)
                {
                    case "ID":
                        id = Unquote(value);
                        section = SymbolSection.Root;
                        break;
                    case "Name":
                        name = Unquote(value);
                        section = SymbolSection.Root;
                        break;
                    case "Scope":
                        scope = Unquote(value);
                        section = SymbolSection.Root;
                        break;
                    case "TemplateSpecializationArgs":
                        templateArgs = Unquote(value);
                        section = SymbolSection.Root;
                        break;
                    case "SymInfo":
                        section = SymbolSection.SymInfo;
                        break;
                    case "CanonicalDeclaration":
                        section = SymbolSection.CanonicalDeclaration;
                        break;
                    case "Definition":
                        section = SymbolSection.Definition;
                        break;
                    default:
                        section = SymbolSection.Other;
                        break;
                }
            }
            else if (indent == 2)
            {
                subSection = LocationSubSection.None;
                switch (section)
                {
                    case SymbolSection.SymInfo when key.SequenceEqual("Kind"):
                        kind = Unquote(value);
                        break;
                    case SymbolSection.CanonicalDeclaration:
                        if (key.SequenceEqual("FileURI"))
                        {
                            declUri = Unquote(value);
                        }
                        else if (key.SequenceEqual("Start"))
                        {
                            subSection = LocationSubSection.Start;
                        }
                        else if (key.SequenceEqual("End"))
                        {
                            subSection = LocationSubSection.End;
                        }

                        break;
                    case SymbolSection.Definition:
                        if (key.SequenceEqual("FileURI"))
                        {
                            defUri = Unquote(value);
                        }
                        else if (key.SequenceEqual("Start"))
                        {
                            subSection = LocationSubSection.Start;
                        }
                        else if (key.SequenceEqual("End"))
                        {
                            subSection = LocationSubSection.End;
                        }

                        break;
                }
            }
            else if (indent == 4 && subSection == LocationSubSection.Start)
            {
                if (section == SymbolSection.CanonicalDeclaration)
                {
                    if (key.SequenceEqual("Line"))
                    {
                        _ = int.TryParse(value, out declLine);
                    }
                    else if (key.SequenceEqual("Column"))
                    {
                        _ = int.TryParse(value, out declCol);
                    }
                }
                else if (section == SymbolSection.Definition)
                {
                    if (key.SequenceEqual("Line"))
                    {
                        _ = int.TryParse(value, out defLine);
                    }
                    else if (key.SequenceEqual("Column"))
                    {
                        _ = int.TryParse(value, out defCol);
                    }
                }
            }
        }

        if (!string.IsNullOrEmpty(declUri))
        {
            canonicalDecl = new ClangdLocation(declUri, declLine, declCol);
        }

        if (!string.IsNullOrEmpty(defUri))
        {
            definition = new ClangdLocation(defUri, defLine, defCol);
        }

        record = !string.IsNullOrEmpty(id)
            ? new ClangdSymbolRecord(id, name, scope, kind, templateArgs, canonicalDecl, definition)
            : null;

        return line == "..." ? reader.ReadLine() : line;
    }

    private static string? ReadRelation(TextReader reader, out ClangdRelationRecord? record)
    {
        string? subjectId = null;
        string? objectId = null;
        var predicate = -1;
        var section = RelationSection.Root;

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (IsDocumentBoundary(line))
            {
                break;
            }

            if (line.Length == 0)
            {
                continue;
            }

            var indent = CountLeadingSpaces(line);
            if (!TrySplitKeyValue(line.AsSpan(indent), out var key, out var value))
            {
                continue;
            }

            if (indent == 0)
            {
                switch (key)
                {
                    case "Subject":
                        section = RelationSection.Subject;
                        break;
                    case "Object":
                        section = RelationSection.Object;
                        break;
                    case "Predicate":
                        predicate = ParseRelationPredicate(value);
                        section = RelationSection.Root;
                        break;
                    default:
                        section = RelationSection.Root;
                        break;
                }
            }
            else if (indent == 2 && key.SequenceEqual("ID"))
            {
                if (section == RelationSection.Subject)
                {
                    subjectId = Unquote(value);
                }
                else if (section == RelationSection.Object)
                {
                    objectId = Unquote(value);
                }
            }
        }

        record = !string.IsNullOrEmpty(subjectId) && !string.IsNullOrEmpty(objectId) && predicate >= 0
            ? new ClangdRelationRecord(subjectId, predicate, objectId)
            : null;

        return line == "..." ? reader.ReadLine() : line;
    }

    private static string? ReadRefsBlock(TextReader reader, Func<string, bool> isTargetWanted,
        Action<string, ClangdRefRecord> onReference, Action? onSkippedBlock)
    {
        string? targetId = null;
        var skipping = false;

        var hasItem = false;
        var refKind = 0;
        string? refUri = null;
        var refLine = 0;
        var refCol = 0;
        string? containerId = null;
        var section = RefItemSection.None;
        var inStart = false;

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (IsDocumentBoundary(line))
            {
                break;
            }

            if (skipping || line.Length == 0)
            {
                continue;
            }

            if (targetId is null)
            {
                var rootIndent = CountLeadingSpaces(line);
                if (rootIndent == 0 && TrySplitKeyValue(line, out var rootKey, out var rootValue) && rootKey.SequenceEqual("ID"))
                {
                    targetId = Unquote(rootValue);
                    if (!isTargetWanted(targetId))
                    {
                        onSkippedBlock?.Invoke();
                        skipping = true;
                    }
                }

                continue;
            }

            // New reference item: "  - Kind:            28"
            if (line.StartsWith("  - ", StringComparison.Ordinal))
            {
                if (hasItem)
                {
                    EmitRef();
                }

                hasItem = true;
                refKind = 0;
                refUri = null;
                refLine = 0;
                refCol = 0;
                containerId = null;
                section = RefItemSection.None;
                inStart = false;

                if (TrySplitKeyValue(line.AsSpan(4), out var itemKey, out var itemValue))
                {
                    HandleRefField(itemKey, itemValue);
                }

                continue;
            }

            if (!hasItem)
            {
                continue;
            }

            var indent = CountLeadingSpaces(line);
            if (!TrySplitKeyValue(line.AsSpan(indent), out var key, out var value))
            {
                continue;
            }

            if (indent == 4)
            {
                HandleRefField(key, value);
            }
            else if (indent == 6)
            {
                inStart = false;
                if (section == RefItemSection.Location)
                {
                    if (key.SequenceEqual("FileURI"))
                    {
                        refUri = Unquote(value);
                    }
                    else if (key.SequenceEqual("Start"))
                    {
                        inStart = true;
                    }
                }
                else if (section == RefItemSection.Container && key.SequenceEqual("ID"))
                {
                    containerId = Unquote(value);
                }
            }
            else if (indent == 8 && section == RefItemSection.Location && inStart)
            {
                if (key.SequenceEqual("Line"))
                {
                    _ = int.TryParse(value, out refLine);
                }
                else if (key.SequenceEqual("Column"))
                {
                    _ = int.TryParse(value, out refCol);
                }
            }
        }

        if (!skipping && hasItem && targetId is not null)
        {
            EmitRef();
        }

        return line == "..." ? reader.ReadLine() : line;

        void HandleRefField(ReadOnlySpan<char> key, ReadOnlySpan<char> value)
        {
            inStart = false;
            switch (key)
            {
                case "Kind":
                    _ = int.TryParse(value, out refKind);
                    section = RefItemSection.None;
                    break;
                case "Location":
                    section = RefItemSection.Location;
                    break;
                case "Container":
                    section = RefItemSection.Container;
                    break;
                default:
                    section = RefItemSection.None;
                    break;
            }
        }

        void EmitRef()
        {
            var location = !string.IsNullOrEmpty(refUri)
                ? new ClangdLocation(refUri, refLine, refCol)
                : null;
            onReference(targetId!, new ClangdRefRecord(refKind, location, containerId));
        }
    }

    private static int ParseRelationPredicate(ReadOnlySpan<char> value)
    {
        if (int.TryParse(value, out var numeric))
        {
            return numeric;
        }

        var unquoted = Unquote(value);
        return unquoted switch
        {
            "BaseOf" => 0,
            "OverriddenBy" => 1,
            _ => -1
        };
    }

    private static bool IsDocumentBoundary(string line)
    {
        return line == "..." || line.StartsWith("---", StringComparison.Ordinal);
    }

    private static int CountLeadingSpaces(string line)
    {
        var i = 0;
        while (i < line.Length && line[i] == ' ')
        {
            i++;
        }

        return i;
    }

    private static bool TrySplitKeyValue(ReadOnlySpan<char> span, out ReadOnlySpan<char> key, out ReadOnlySpan<char> value)
    {
        var colonIndex = span.IndexOf(':');
        if (colonIndex <= 0)
        {
            key = default;
            value = default;
            return false;
        }

        key = span[..colonIndex];
        value = span[(colonIndex + 1)..].Trim();
        return true;
    }

    internal static string Unquote(ReadOnlySpan<char> value)
    {
        if (value.Length < 2)
        {
            return value.ToString();
        }

        if (value[0] == '\'' && value[^1] == '\'')
        {
            var inner = value[1..^1];
            return inner.Contains("''", StringComparison.Ordinal)
                ? inner.ToString().Replace("''", "'", StringComparison.Ordinal)
                : inner.ToString();
        }

        if (value[0] == '"' && value[^1] == '"')
        {
            var inner = value[1..^1];
            if (!inner.Contains('\\'))
            {
                return inner.ToString();
            }

            var chars = new char[inner.Length];
            var length = 0;
            for (var i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\\' && i + 1 < inner.Length)
                {
                    i++;
                    chars[length++] = inner[i] switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        '"' => '"',
                        '\\' => '\\',
                        var other => other
                    };
                }
                else
                {
                    chars[length++] = inner[i];
                }
            }

            return new string(chars, 0, length);
        }

        return value.ToString();
    }

    private enum SymbolSection
    {
        Root,
        SymInfo,
        CanonicalDeclaration,
        Definition,
        Other
    }

    private enum LocationSubSection
    {
        None,
        Start,
        End
    }

    private enum RelationSection
    {
        Root,
        Subject,
        Object
    }

    private enum RefItemSection
    {
        None,
        Location,
        Container
    }
}

internal sealed record ClangdLocation(string FileUri, int Line, int Column);

internal sealed record ClangdSymbolRecord(
    string Id,
    string Name,
    string Scope,
    string Kind,
    string TemplateSpecializationArgs,
    ClangdLocation? CanonicalDeclaration,
    ClangdLocation? Definition);

internal sealed record ClangdRelationRecord(string SubjectId, int Predicate, string ObjectId);

internal sealed record ClangdRefRecord(int Kind, ClangdLocation? Location, string? ContainerId);
