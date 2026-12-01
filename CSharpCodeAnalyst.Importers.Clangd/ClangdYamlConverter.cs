using CSharpCodeAnalyst.CodeGraph.Graph;

namespace CSharpCodeAnalyst.Importers.Clangd;

/// <summary>
///     Converts one or more YAML index files produced by <c>clangd-indexer --format=yaml</c> into
///     a <see cref="CodeGraph.Graph.CodeGraph" />.
///     <para>
///         Runs in two streaming passes over the input files so multi-hundred-MB indices (which
///         typically contain 90%+ system and third-party headers) stay small in memory:
///     </para>
///     <list type="number">
///         <item>
///             Pass 1 reads <c>!Symbol</c> and <c>!Relations</c> blocks, keeps only symbols inside
///             the configured source root prefix, builds the element hierarchy, detects Qt signal
///             declarations from readable headers, and wires inheritance (<c>BaseOf</c>) and virtual
///             overrides (<c>OverriddenBy</c>).
///         </item>
///         <item>
///             Pass 2 reads <c>!Refs</c> blocks, skips targets that are not part of the graph right
///             away (except <c>QObject::connect</c> / <c>QObject::disconnect</c> call sites), and
///             maps reference occurrences (<c>RefKind::Reference</c>, bit 4) to
///             <see cref="RelationshipType.Calls" />, <see cref="RelationshipType.Creates" /> and
///             <see cref="RelationshipType.Uses" /> with their call-site locations.
///         </item>
///         <item>
///             Finally, if any Qt signals or <c>QObject::connect</c>/<c>disconnect</c> calls were
///             found and the referenced source files are readable on disk, Qt signals are modelled
///             as <see cref="CodeElementType.Event" /> with <see cref="RelationshipType.Invokes" />,
///             <see cref="RelationshipType.Handles" /> and
///             <see cref="RelationshipAttribute.EventRegistration" /> /
///             <see cref="RelationshipAttribute.EventUnregistration" /> edges.
///         </item>
///     </list>
/// </summary>
public sealed class ClangdYamlConverter
{
    /// <summary><c>clang::clangd::RefKind::Reference</c> (<c>1 &lt;&lt; 2</c>).</summary>
    private const int RefKindReferenceBit = 4;

    /// <summary><c>clang::clangd::RelationKind::BaseOf</c>.</summary>
    private const int RelationPredicateBaseOf = 0;

    /// <summary><c>clang::clangd::RelationKind::OverriddenBy</c>.</summary>
    private const int RelationPredicateOverriddenBy = 1;

    private static readonly HashSet<string> TypeKinds = ["Class", "Struct", "Union", "Enum"];

    private static readonly HashSet<string> MemberKinds =
    [
        "InstanceMethod", "StaticMethod", "Function", "ConversionFunction",
        "Constructor", "Destructor",
        "Field", "StaticProperty", "Variable"
    ];

    private readonly ClangdHierarchyMode _hierarchyMode;
    private readonly string? _sourceRoot;
    private readonly StringComparison _pathComparison;

    /// <summary>
    ///     Name of the synthetic class created on demand below a namespace to hold C++ free functions
    ///     and global/namespace-scope variables. Putting them inside a type gives them container level
    ///     20 (matching real classes for cycle detection) and makes them visible in <c>TypeGraph</c> /
    ///     DSM / system metrics. The leading underscore keeps it sorted at the top of the tree view.
    /// </summary>
    public const string FreeFunctionsClassName = "_free";

    private readonly Dictionary<string, CodeElement> _elementsById = new();
    private readonly Dictionary<string, CodeElement> _namespacesByPath = new();
    private readonly Dictionary<string, CodeElement> _freeClassByNamespaceId = new();
    private readonly Dictionary<string, CodeElement> _typesByQualifiedName = new();
    private readonly Dictionary<string, string> _enumConstantToEnumId = new();
    private readonly Dictionary<string, HashSet<string>> _directBaseTypesByDerivedId = new();
    private readonly Dictionary<(string SourceId, string TargetId, RelationshipType Type), Relationship> _relationships = new();

    private readonly HashSet<string> _qtConnectIds = [];
    private readonly HashSet<string> _qtDisconnectIds = [];
    private readonly HashSet<string> _qtSignalIds = [];
    private readonly HashSet<QtConnectCallSite> _qtConnectCalls = [];
    private readonly Dictionary<string, HashSet<int>?> _signalLinesByFile = new();
    private readonly Dictionary<string, QtSourceScanner.SourceIndex?> _sourceIndexByFile = new();

    private CodeElement _assembly = null!;
    private CodeElement? _globalNamespace;
    private int _nextSyntheticId = 1;

    /// <param name="hierarchyMode">Where the namespaces come from.</param>
    /// <param name="sourceRoot">
    ///     Optional path prefix (POSIX or Windows, or <c>file://</c> URI) identifying the project's
    ///     own source tree. Symbols declared and defined outside it (system headers, third-party
    ///     dependencies) are excluded. Required for <see cref="ClangdHierarchyMode.Directories" />.
    /// </param>
    public ClangdYamlConverter(ClangdHierarchyMode hierarchyMode = ClangdHierarchyMode.Declared, string? sourceRoot = null)
    {
        var normalizedRoot = NormalizeRootPrefix(sourceRoot);
        if (hierarchyMode == ClangdHierarchyMode.Directories && string.IsNullOrEmpty(normalizedRoot))
        {
            throw new ArgumentException("A source root prefix is required to derive the hierarchy from directories.", nameof(sourceRoot));
        }

        _hierarchyMode = hierarchyMode;
        _sourceRoot = normalizedRoot;
        _pathComparison = normalizedRoot is not null && IsWindowsDrivePath(normalizedRoot)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
    }

    /// <summary>Symbols dropped because their location was outside the configured source root.</summary>
    public int SkippedExternalSymbols { get; private set; }

    /// <summary>Relations or references whose source or target was not part of the graph.</summary>
    public int SkippedUnresolvedReferences { get; private set; }

    public CodeGraph.Graph.CodeGraph Convert(string yamlFile, string assemblyName,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        return Convert([yamlFile], assemblyName, progress, cancellationToken);
    }

    public CodeGraph.Graph.CodeGraph Convert(IReadOnlyList<string> yamlFiles, string assemblyName,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (yamlFiles.Count == 0)
        {
            throw new ArgumentException("At least one clangd YAML file is required.", nameof(yamlFiles));
        }

        foreach (var file in yamlFiles)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("clangd YAML index file not found.", file);
            }
        }

        ResetState(assemblyName);

        var seenSymbolIds = new HashSet<string>();
        var namespaceIdsByPath = new Dictionary<string, string>();
        var typeSymbols = new List<PreparedSymbol>();
        var memberSymbols = new List<PreparedSymbol>();
        var enumConstantSymbols = new List<PreparedSymbol>();
        var relations = new List<ClangdRelationRecord>();

        // Pass 1: collect symbols inside the source root, QObject::connect/disconnect ids, and all relations.
        progress?.Report("Reading symbols and relations ...");
        foreach (var file in yamlFiles)
        {
            using var reader = new StreamReader(file);
            ClangdYamlReader.ReadSymbolsAndRelations(
                reader,
                symbol => CollectSymbol(symbol, seenSymbolIds, namespaceIdsByPath, typeSymbols, memberSymbols, enumConstantSymbols),
                relation => relations.Add(relation),
                cancellationToken);
        }

        // Detect Qt signals declared under "signals:" / "Q_SIGNALS:" in readable headers.
        DetectHeaderSignals(memberSymbols);

        // Build types outer-before-inner so nested types attach to their enclosing type.
        foreach (var typeSymbol in typeSymbols.OrderBy(s => s.ScopeParts.Count))
        {
            CreateType(typeSymbol, namespaceIdsByPath);
        }

        // Build methods, signals, constructors, destructors, fields and free functions/variables.
        foreach (var memberSymbol in memberSymbols)
        {
            CreateMember(memberSymbol, namespaceIdsByPath);
        }

        // Map enum constants to their enclosing Enum type so usages lift to the Enum.
        foreach (var constant in enumConstantSymbols)
        {
            if (constant.ScopeKey.Length > 0 &&
                _typesByQualifiedName.TryGetValue(constant.ScopeKey, out var owner) &&
                owner.ElementType == CodeElementType.Enum)
            {
                _enumConstantToEnumId[constant.Symbol.Id] = owner.Id;
            }
        }

        // Apply BaseOf / OverriddenBy relations before Pass 2 so constructor base-calls and
        // inheritance edges are already known.
        foreach (var relation in relations)
        {
            AddRelation(relation);
        }

        // Pass 2: stream !Refs blocks and wire Calls / Creates / Uses edges + collect Qt connect sites.
        progress?.Report("Reading references ...");
        foreach (var file in yamlFiles)
        {
            using var reader = new StreamReader(file);
            ClangdYamlReader.ReadReferences(
                reader,
                IsTargetWanted,
                ProcessReference,
                () => SkippedUnresolvedReferences++,
                cancellationToken);
        }

        if (_qtSignalIds.Count > 0 || _qtConnectCalls.Count > 0)
        {
            ApplyQtSignalSlotRelationships();
        }

        RemoveEmptyNamespaces();

        return new CodeGraph.Graph.CodeGraph { Nodes = new Dictionary<string, CodeElement>(_elementsById) };
    }

    private void ResetState(string assemblyName)
    {
        _elementsById.Clear();
        _namespacesByPath.Clear();
        _freeClassByNamespaceId.Clear();
        _typesByQualifiedName.Clear();
        _enumConstantToEnumId.Clear();
        _directBaseTypesByDerivedId.Clear();
        _relationships.Clear();
        _qtConnectIds.Clear();
        _qtDisconnectIds.Clear();
        _qtSignalIds.Clear();
        _qtConnectCalls.Clear();
        _signalLinesByFile.Clear();
        _sourceIndexByFile.Clear();
        _globalNamespace = null;
        _nextSyntheticId = 1;
        SkippedExternalSymbols = 0;
        SkippedUnresolvedReferences = 0;

        var cleanAssemblyName = Sanitize(assemblyName);
        if (cleanAssemblyName.Length == 0)
        {
            cleanAssemblyName = "Project";
        }

        _assembly = new CodeElement("assembly", CodeElementType.Assembly, cleanAssemblyName, cleanAssemblyName, null);
        _elementsById[_assembly.Id] = _assembly;
    }

    private void CollectSymbol(
        ClangdSymbolRecord symbol,
        HashSet<string> seenSymbolIds,
        Dictionary<string, string> namespaceIdsByPath,
        List<PreparedSymbol> typeSymbols,
        List<PreparedSymbol> memberSymbols,
        List<PreparedSymbol> enumConstantSymbols)
    {
        if (!seenSymbolIds.Add(symbol.Id))
        {
            return;
        }

        // Track QObject::connect and QObject::disconnect even though Qt headers live outside SourceRoot.
        if (symbol.Scope == "QObject::")
        {
            if (symbol.Name == "connect")
            {
                _qtConnectIds.Add(symbol.Id);
            }
            else if (symbol.Name == "disconnect")
            {
                _qtDisconnectIds.Add(symbol.Id);
            }
        }

        var isType = TypeKinds.Contains(symbol.Kind);
        var isMember = !isType && MemberKinds.Contains(symbol.Kind);
        var isEnumConstant = !isType && !isMember && symbol.Kind == "EnumConstant";
        var isNamespace = !isType && !isMember && !isEnumConstant && symbol.Kind == "Namespace";

        if (!isType && !isMember && !isEnumConstant && !isNamespace)
        {
            return;
        }

        var declPath = NormalizeFileUri(symbol.CanonicalDeclaration?.FileUri);
        var defPath = NormalizeFileUri(symbol.Definition?.FileUri);

        if (isNamespace)
        {
            // Remember the symbol id for declared namespaces that live inside the source root.
            // Namespaces are still created on demand from types/members so a namespace whose first
            // declaration happened to sit in a third-party header is never lost.
            if (MatchesSourceRoot(declPath) || MatchesSourceRoot(defPath))
            {
                var nsParts = SplitScope(symbol.Scope);
                var nsName = Sanitize(symbol.Name);
                if (nsName.Length > 0)
                {
                    nsParts.Add(nsName);
                    namespaceIdsByPath.TryAdd(string.Join("::", nsParts), symbol.Id);
                }
            }

            return;
        }

        var declMatches = MatchesSourceRoot(declPath);
        var defMatches = MatchesSourceRoot(defPath);
        if (!declMatches && !defMatches)
        {
            SkippedExternalSymbols++;
            return;
        }

        var primaryPath = declMatches ? declPath : defPath;
        var scopeParts = SplitScope(symbol.Scope);
        var prepared = new PreparedSymbol(symbol, scopeParts, string.Join("::", scopeParts), declPath, defPath, primaryPath);

        if (isType)
        {
            typeSymbols.Add(prepared);
        }
        else if (isMember)
        {
            memberSymbols.Add(prepared);
        }
        else
        {
            enumConstantSymbols.Add(prepared);
        }
    }

    private void DetectHeaderSignals(List<PreparedSymbol> memberSymbols)
    {
        foreach (var prepared in memberSymbols)
        {
            if (prepared.Symbol.Kind != "InstanceMethod" ||
                prepared.Symbol.CanonicalDeclaration is null ||
                string.IsNullOrEmpty(prepared.DeclPath) ||
                !MatchesSourceRoot(prepared.DeclPath))
            {
                continue;
            }

            var displayPath = ToDisplayPath(prepared.DeclPath);
            var signalLines = GetSignalLines(displayPath);
            if (signalLines is not null && signalLines.Contains(prepared.Symbol.CanonicalDeclaration.Line))
            {
                _qtSignalIds.Add(prepared.Symbol.Id);
            }
        }
    }

    private void CreateType(PreparedSymbol prepared, Dictionary<string, string> namespaceIdsByPath)
    {
        var symbol = prepared.Symbol;
        var name = BuildElementName(symbol.Name, symbol.TemplateSpecializationArgs);

        // Nested types stay below their enclosing type in both hierarchy modes.
        CodeElement parent;
        if (prepared.ScopeKey.Length > 0 && _typesByQualifiedName.TryGetValue(prepared.ScopeKey, out var outerType))
        {
            parent = outerType;
        }
        else if (_hierarchyMode == ClangdHierarchyMode.Directories)
        {
            parent = ResolveDirectoryNamespace(prepared.PrimaryPath);
        }
        else if (prepared.ScopeParts.Count == 0)
        {
            parent = GetGlobalNamespace();
        }
        else
        {
            parent = EnsureNamespaceChain(prepared.ScopeParts, namespaceIdsByPath);
        }

        var elementType = symbol.Kind switch
        {
            "Struct" or "Union" => CodeElementType.Struct,
            "Enum" => CodeElementType.Enum,
            _ => CodeElementType.Class
        };

        var element = new CodeElement(symbol.Id, elementType, name, parent.FullName + "." + name, parent);
        parent.Children.Add(element);
        AddSymbolLocations(element, prepared);
        _elementsById[symbol.Id] = element;

        var qualifiedName = prepared.ScopeKey.Length == 0 ? name : prepared.ScopeKey + "::" + name;
        _typesByQualifiedName.TryAdd(qualifiedName, element);
    }

    private void CreateMember(PreparedSymbol prepared, Dictionary<string, string> namespaceIdsByPath)
    {
        var symbol = prepared.Symbol;
        var name = BuildElementName(symbol.Name, symbol.TemplateSpecializationArgs);

        CodeElement parent;
        var ownedByType = false;
        if (prepared.ScopeKey.Length > 0 && _typesByQualifiedName.TryGetValue(prepared.ScopeKey, out var ownerType))
        {
            parent = ownerType;
            ownedByType = true;
        }
        else
        {
            CodeElement targetNamespace;
            if (_hierarchyMode == ClangdHierarchyMode.Directories)
            {
                targetNamespace = ResolveDirectoryNamespace(prepared.PrimaryPath);
            }
            else if (prepared.ScopeParts.Count == 0)
            {
                targetNamespace = GetGlobalNamespace();
            }
            else
            {
                targetNamespace = EnsureNamespaceChain(prepared.ScopeParts, namespaceIdsByPath);
            }

            parent = GetOrCreateFreeClass(targetNamespace);
        }

        var (elementType, memberRole) = _qtSignalIds.Contains(symbol.Id)
            ? (CodeElementType.Event, MemberRole.Unknown)
            : MapMemberKind(symbol.Kind, ownedByType);

        var element = new CodeElement(symbol.Id, elementType, name, parent.FullName + "." + name, parent)
        {
            MemberRole = memberRole
        };
        parent.Children.Add(element);
        AddSymbolLocations(element, prepared);
        _elementsById[symbol.Id] = element;
    }

    private static (CodeElementType ElementType, MemberRole Role) MapMemberKind(string kind, bool ownedByType)
    {
        return kind switch
        {
            "Constructor" => (CodeElementType.Method, ownedByType ? MemberRole.Constructor : MemberRole.Normal),
            "Destructor" => (CodeElementType.Method, ownedByType ? MemberRole.Finalizer : MemberRole.Normal),
            "InstanceMethod" or "StaticMethod" or "Function" or "ConversionFunction" => (CodeElementType.Method, MemberRole.Normal),
            "Field" or "StaticProperty" or "Variable" => (CodeElementType.Field, MemberRole.Unknown),
            _ => (CodeElementType.Other, MemberRole.Unknown)
        };
    }

    private void AddRelation(ClangdRelationRecord relation)
    {
        if (relation.SubjectId == relation.ObjectId)
        {
            return;
        }

        if (!_elementsById.TryGetValue(relation.SubjectId, out var subject) ||
            !_elementsById.TryGetValue(relation.ObjectId, out var obj))
        {
            SkippedUnresolvedReferences++;
            return;
        }

        // In clangd: Subject BaseOf Object (Object inherits Subject)
        //            Subject OverriddenBy Object (Object overrides Subject)
        switch (relation.Predicate)
        {
            case RelationPredicateBaseOf:
                AddRelationship(obj, subject, RelationshipType.Inherits, null);
                if (!_directBaseTypesByDerivedId.TryGetValue(obj.Id, out var bases))
                {
                    bases = [];
                    _directBaseTypesByDerivedId[obj.Id] = bases;
                }

                bases.Add(subject.Id);
                break;

            case RelationPredicateOverriddenBy:
                AddRelationship(obj, subject, RelationshipType.Overrides, null);
                break;
        }
    }

    private bool IsTargetWanted(string targetId)
    {
        return _elementsById.ContainsKey(targetId) ||
               _enumConstantToEnumId.ContainsKey(targetId) ||
               _qtConnectIds.Contains(targetId) ||
               _qtDisconnectIds.Contains(targetId);
    }

    private void ProcessReference(string rawTargetId, ClangdRefRecord reference)
    {
        // Only actual references produce dependency edges; declarations and definitions do not.
        if ((reference.Kind & RefKindReferenceBit) == 0)
        {
            return;
        }

        // Record QObject::connect / QObject::disconnect call sites inside our graph for Qt post-processing.
        var isConnect = _qtConnectIds.Contains(rawTargetId);
        var isDisconnect = !isConnect && _qtDisconnectIds.Contains(rawTargetId);
        if (isConnect || isDisconnect)
        {
            if (reference.Location is not null &&
                !string.IsNullOrEmpty(reference.ContainerId) &&
                _elementsById.ContainsKey(reference.ContainerId))
            {
                var normalizedPath = NormalizeFileUri(reference.Location.FileUri);
                if (!string.IsNullOrEmpty(normalizedPath))
                {
                    _qtConnectCalls.Add(new QtConnectCallSite(
                        reference.ContainerId,
                        ToDisplayPath(normalizedPath),
                        reference.Location.Line,
                        reference.Location.Column,
                        isDisconnect));
                }
            }

            return;
        }

        if (string.IsNullOrEmpty(reference.ContainerId) ||
            !_elementsById.TryGetValue(reference.ContainerId, out var source))
        {
            SkippedUnresolvedReferences++;
            return;
        }

        var resolvedTargetId = _enumConstantToEnumId.GetValueOrDefault(rawTargetId, rawTargetId);
        if (!_elementsById.TryGetValue(resolvedTargetId, out var target))
        {
            SkippedUnresolvedReferences++;
            return;
        }

        if (source.Id == target.Id)
        {
            return;
        }

        var location = CreateSourceLocation(reference.Location);

        if (target.MemberRole == MemberRole.Constructor)
        {
            AddRelationship(source, target, RelationshipType.Calls, location);

            // Mirror the C# parser: constructing a type emits Creates on the type itself, except
            // for delegating/base constructor calls inside a constructor of the same or derived type.
            var constructedType = target.Parent;
            if (constructedType is not null &&
                IsTypeElement(constructedType) &&
                constructedType.Id != source.Parent?.Id &&
                !(source.MemberRole == MemberRole.Constructor && IsDirectBaseType(source.Parent?.Id, constructedType.Id)))
            {
                AddRelationship(source, constructedType, RelationshipType.Creates, location);
            }

            return;
        }

        // Qt signals already recognized from headers also start as Calls here and are split into
        // Invokes vs. Uses [EventRegistration/EventUnregistration] in ApplyQtSignalSlotRelationships.
        if (target.ElementType is CodeElementType.Method or CodeElementType.Event)
        {
            AddRelationship(source, target, RelationshipType.Calls, location);
            return;
        }

        // A derived class's base-class specifier shows up both in !Relations (BaseOf) and in !Refs
        // (Container = derived class). Keep Inherits without duplicating it as a Uses edge.
        if (IsDirectBaseType(source.Id, target.Id))
        {
            return;
        }

        AddRelationship(source, target, RelationshipType.Uses, location);
    }

    /// <summary>
    ///     Resolves Qt <c>connect(...)</c> / <c>disconnect(...)</c> calls using their exact clangd
    ///     positions and argument spans from the readable source files, then rewrites signal/slot
    ///     edges to mirror the C# event model (<see cref="CodeElementType.Event" />,
    ///     <see cref="RelationshipType.Invokes" />, <see cref="RelationshipType.Handles" />,
    ///     <see cref="RelationshipAttribute.EventRegistration" /> /
    ///     <see cref="RelationshipAttribute.EventUnregistration" />).
    /// </summary>
    private void ApplyQtSignalSlotRelationships()
    {
        var consumedSignalLocations = new HashSet<(string SourceId, string TargetId, SourceLocation Location)>();
        var consumedSlotLocations = new HashSet<(string SourceId, string TargetId, SourceLocation Location)>();
        var connections = new List<ResolvedQtConnection>();

        // Step A: pair each QObject::connect/disconnect call site with its clangd-resolved signal and slot.
        foreach (var callSite in _qtConnectCalls)
        {
            var sourceIndex = GetSourceIndex(callSite.DisplayFilePath);
            if (sourceIndex is null)
            {
                continue;
            }

            var args = QtSourceScanner.ParseConnectArguments(sourceIndex, callSite.ZeroBasedLine, callSite.ZeroBasedColumn);
            if (args is null || args.Count < 3)
            {
                continue;
            }

            if (!_elementsById.TryGetValue(callSite.ContainerId, out var container))
            {
                continue;
            }

            var callRelationships = container.Relationships
                .Where(r => r.Type == RelationshipType.Calls)
                .ToList();

            var signalMatch = FindMemberPointerInArg(callRelationships, callSite.DisplayFilePath, sourceIndex, args[1], excludeLocation: null);

            // Standard 4+ arg form: connect(sender, &S::sig, receiver, &R::slot [, type]) -> slot in arg 3.
            // 3-arg form or member overload with connection type: connect(sender, &S::sig, &slot [, type]) -> slot in arg 2.
            RefMatch? slotMatch = null;
            if (args.Count >= 4)
            {
                slotMatch = FindMemberPointerInArg(callRelationships, callSite.DisplayFilePath, sourceIndex, args[3], signalMatch?.Location);
            }

            slotMatch ??= FindMemberPointerInArg(callRelationships, callSite.DisplayFilePath, sourceIndex, args[2], signalMatch?.Location);

            if (signalMatch is not null)
            {
                _qtSignalIds.Add(signalMatch.TargetId);
                consumedSignalLocations.Add((container.Id, signalMatch.TargetId, signalMatch.Location));
            }

            if (slotMatch is not null)
            {
                consumedSlotLocations.Add((container.Id, slotMatch.TargetId, slotMatch.Location));
            }

            if (signalMatch is not null || slotMatch is not null)
            {
                var callSiteLoc = new SourceLocation(callSite.DisplayFilePath, callSite.ZeroBasedLine + 1, callSite.ZeroBasedColumn + 1);
                connections.Add(new ResolvedQtConnection(container.Id, signalMatch?.TargetId, slotMatch?.TargetId, callSite.IsDisconnect, callSiteLoc));
            }
        }

        // Step B: upgrade any signal discovered solely through connect(...) to CodeElementType.Event.
        foreach (var signalId in _qtSignalIds)
        {
            UpgradeToEventElement(signalId);
        }

        // Step C: rewrite Calls edges touching signals (-> Invokes / Uses) and connected slots (-> Uses).
        foreach (var source in _elementsById.Values)
        {
            var calls = source.Relationships.Where(r => r.Type == RelationshipType.Calls).ToList();
            foreach (var rel in calls)
            {
                if (!_elementsById.TryGetValue(rel.TargetId, out var target))
                {
                    continue;
                }

                var isSignalTarget = _qtSignalIds.Contains(rel.TargetId);
                var hasConsumedSlot = rel.SourceLocations.Any(loc => consumedSlotLocations.Contains((source.Id, target.Id, loc)));

                if (!isSignalTarget && !hasConsumedSlot)
                {
                    continue;
                }

                if (isSignalTarget)
                {
                    var remainingEmitLocations = new List<SourceLocation>();
                    var slotForwardLocations = new List<SourceLocation>();

                    foreach (var loc in rel.SourceLocations)
                    {
                        var key = (source.Id, target.Id, loc);
                        if (consumedSignalLocations.Contains(key))
                        {
                            // EventRegistration / EventUnregistration is added in Step D.
                            continue;
                        }

                        if (consumedSlotLocations.Contains(key))
                        {
                            // Signal passed as the slot in signal-to-signal forwarding.
                            slotForwardLocations.Add(loc);
                            continue;
                        }

                        remainingEmitLocations.Add(loc);
                    }

                    RemoveRelationship(source, rel);

                    foreach (var loc in slotForwardLocations)
                    {
                        AddRelationship(source, target, RelationshipType.Uses, loc);
                    }

                    if (remainingEmitLocations.Count > 0)
                    {
                        foreach (var loc in remainingEmitLocations)
                        {
                            AddRelationship(source, target, RelationshipType.Invokes, loc);
                        }
                    }
                    else if (rel.SourceLocations.Count == 0)
                    {
                        AddRelationship(source, target, RelationshipType.Invokes, null);
                    }
                }
                else
                {
                    // Ordinary method connected as a slot: move connect-site refs to Uses, keep any
                    // genuine direct call sites as Calls.
                    var remainingCallLocations = new List<SourceLocation>();
                    foreach (var loc in rel.SourceLocations)
                    {
                        if (consumedSlotLocations.Contains((source.Id, target.Id, loc)))
                        {
                            AddRelationship(source, target, RelationshipType.Uses, loc);
                        }
                        else
                        {
                            remainingCallLocations.Add(loc);
                        }
                    }

                    if (remainingCallLocations.Count == 0)
                    {
                        RemoveRelationship(source, rel);
                    }
                    else
                    {
                        rel.SourceLocations = remainingCallLocations;
                    }
                }
            }
        }

        // Step D: emit EventRegistration/EventUnregistration and Handles edges for resolved connections.
        // Handles intentionally carries no EventRegistration attribute: in Qt a missing disconnect is
        // normal (connections end when sender or receiver is destroyed), so the Event Registration
        // analyzer should not flag them as leaks.
        foreach (var connection in connections)
        {
            if (connection.SignalId is null ||
                !_elementsById.TryGetValue(connection.ContainerId, out var container) ||
                !_elementsById.TryGetValue(connection.SignalId, out var signal))
            {
                continue;
            }

            var attribute = connection.IsDisconnect
                ? RelationshipAttribute.EventUnregistration
                : RelationshipAttribute.EventRegistration;
            AddRelationship(container, signal, RelationshipType.Uses, connection.CallSiteLocation, attribute);

            if (!connection.IsDisconnect &&
                connection.SlotId is not null &&
                _elementsById.TryGetValue(connection.SlotId, out var slot) &&
                slot.Id != signal.Id)
            {
                AddRelationship(slot, signal, RelationshipType.Handles, connection.CallSiteLocation);
            }
        }
    }

    private RefMatch? FindMemberPointerInArg(
        List<Relationship> callRelationships,
        string displayFilePath,
        QtSourceScanner.SourceIndex sourceIndex,
        QtSourceScanner.ArgumentSpan argSpan,
        SourceLocation? excludeLocation)
    {
        RefMatch? best = null;
        var bestOffset = int.MaxValue;

        foreach (var rel in callRelationships)
        {
            foreach (var loc in rel.SourceLocations)
            {
                if (loc.File != displayFilePath || loc.Equals(excludeLocation))
                {
                    continue;
                }

                var zeroLine = loc.Line - 1;
                var zeroCol = loc.Column - 1;
                var offset = sourceIndex.GetOffset(zeroLine, zeroCol);
                if (offset < 0 || offset >= bestOffset || !argSpan.ContainsOffset(offset))
                {
                    continue;
                }

                if (!QtSourceScanner.IsNonCallReferenceAt(sourceIndex, zeroLine, zeroCol))
                {
                    continue;
                }

                bestOffset = offset;
                best = new RefMatch(rel.TargetId, loc);
            }
        }

        return best;
    }

    private void UpgradeToEventElement(string symbolId)
    {
        if (!_elementsById.TryGetValue(symbolId, out var existing) ||
            existing.ElementType == CodeElementType.Event)
        {
            return;
        }

        var upgraded = new CodeElement(existing.Id, CodeElementType.Event, existing.Name, existing.FullName, existing.Parent)
        {
            IsExternal = existing.IsExternal,
            IsGenerated = existing.IsGenerated,
            AccessLevel = existing.AccessLevel,
            MemberRole = MemberRole.Unknown
        };
        upgraded.SourceLocations.AddRange(existing.SourceLocations);
        foreach (var rel in existing.Relationships)
        {
            upgraded.Relationships.Add(rel);
        }

        foreach (var child in existing.Children)
        {
            child.Parent = upgraded;
            upgraded.Children.Add(child);
        }

        if (existing.Parent is not null)
        {
            existing.Parent.Children.Remove(existing);
            existing.Parent.Children.Add(upgraded);
        }

        _elementsById[symbolId] = upgraded;
    }

    private HashSet<int>? GetSignalLines(string displayFilePath)
    {
        if (_signalLinesByFile.TryGetValue(displayFilePath, out var cached))
        {
            return cached;
        }

        HashSet<int>? lines = null;
        try
        {
            if (File.Exists(displayFilePath))
            {
                lines = QtSourceScanner.FindSignalLines(File.ReadAllText(displayFilePath));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lines = null;
        }

        _signalLinesByFile[displayFilePath] = lines;
        return lines;
    }

    private QtSourceScanner.SourceIndex? GetSourceIndex(string displayFilePath)
    {
        if (_sourceIndexByFile.TryGetValue(displayFilePath, out var cached))
        {
            return cached;
        }

        QtSourceScanner.SourceIndex? index = null;
        try
        {
            if (File.Exists(displayFilePath))
            {
                index = new QtSourceScanner.SourceIndex(File.ReadAllText(displayFilePath));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            index = null;
        }

        _sourceIndexByFile[displayFilePath] = index;
        return index;
    }

    private bool IsDirectBaseType(string? derivedId, string baseId)
    {
        return derivedId is not null &&
               _directBaseTypesByDerivedId.TryGetValue(derivedId, out var bases) &&
               bases.Contains(baseId);
    }

    private static bool IsTypeElement(CodeElement element)
    {
        return element.ElementType is CodeElementType.Class
            or CodeElementType.Struct
            or CodeElementType.Interface
            or CodeElementType.Record
            or CodeElementType.Enum;
    }

    private void AddRelationship(CodeElement source, CodeElement target, RelationshipType type, SourceLocation? location,
        RelationshipAttribute attributes = RelationshipAttribute.None)
    {
        if (source.Id == target.Id)
        {
            return;
        }

        var key = (source.Id, target.Id, type);
        if (_relationships.TryGetValue(key, out var existing))
        {
            if (attributes != RelationshipAttribute.None)
            {
                existing.Attributes |= attributes;
            }

            if (location is not null && !existing.SourceLocations.Contains(location))
            {
                existing.SourceLocations.Add(location);
            }

            return;
        }

        var relationship = new Relationship(source.Id, target.Id, type, attributes);
        if (location is not null)
        {
            relationship.SourceLocations.Add(location);
        }

        _relationships[key] = relationship;
        source.Relationships.Add(relationship);
    }

    private void RemoveRelationship(CodeElement source, Relationship relationship)
    {
        source.Relationships.Remove(relationship);
        _relationships.Remove((relationship.SourceId, relationship.TargetId, relationship.Type));
    }

    private void AddSymbolLocations(CodeElement element, PreparedSymbol prepared)
    {
        var declLocation = MatchesSourceRoot(prepared.DeclPath)
            ? CreateSourceLocation(prepared.Symbol.CanonicalDeclaration, prepared.DeclPath)
            : null;
        if (declLocation is not null)
        {
            element.SourceLocations.Add(declLocation);
        }

        var defLocation = MatchesSourceRoot(prepared.DefPath)
            ? CreateSourceLocation(prepared.Symbol.Definition, prepared.DefPath)
            : null;
        if (defLocation is not null && !element.SourceLocations.Contains(defLocation))
        {
            element.SourceLocations.Add(defLocation);
        }
    }

    private static SourceLocation? CreateSourceLocation(ClangdLocation? location, string? normalizedPath = null)
    {
        if (location is null)
        {
            return null;
        }

        var path = normalizedPath ?? NormalizeFileUri(location.FileUri);
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        // clangd positions are 0-based (LSP convention); CodeGraph SourceLocations are 1-based.
        return new SourceLocation(ToDisplayPath(path), location.Line + 1, location.Column + 1);
    }

    private CodeElement GetOrCreateFreeClass(CodeElement parentNamespace)
    {
        if (_freeClassByNamespaceId.TryGetValue(parentNamespace.Id, out var existing))
        {
            return existing;
        }

        var id = $"free_{parentNamespace.Id}";
        var element = new CodeElement(id, CodeElementType.Class, FreeFunctionsClassName,
            parentNamespace.FullName + "." + FreeFunctionsClassName, parentNamespace);
        parentNamespace.Children.Add(element);
        _elementsById[id] = element;
        _freeClassByNamespaceId[parentNamespace.Id] = element;
        return element;
    }

    private CodeElement GetGlobalNamespace()
    {
        if (_globalNamespace is null)
        {
            _globalNamespace = new CodeElement("global-namespace", CodeElementType.Namespace,
                CodeElement.GlobalNamespaceName, _assembly.FullName + "." + CodeElement.GlobalNamespaceName, _assembly);
            _assembly.Children.Add(_globalNamespace);
            _elementsById[_globalNamespace.Id] = _globalNamespace;
        }

        return _globalNamespace;
    }

    private CodeElement EnsureNamespaceChain(List<string> parts, Dictionary<string, string>? namespaceIdsByPath = null)
    {
        var parent = _assembly;
        var path = string.Empty;
        for (var i = 0; i < parts.Count; i++)
        {
            path = path.Length == 0 ? parts[i] : path + "::" + parts[i];
            if (_namespacesByPath.TryGetValue(path, out var existing))
            {
                parent = existing;
                continue;
            }

            string id;
            if (namespaceIdsByPath is not null &&
                namespaceIdsByPath.TryGetValue(path, out var clangdId) &&
                !_elementsById.ContainsKey(clangdId))
            {
                id = clangdId;
            }
            else
            {
                id = $"ns_{_nextSyntheticId++}";
            }

            var element = new CodeElement(id, CodeElementType.Namespace, parts[i], parent.FullName + "." + parts[i], parent);
            parent.Children.Add(element);
            _elementsById[id] = element;
            _namespacesByPath[path] = element;
            parent = element;
        }

        return parent;
    }

    private CodeElement ResolveDirectoryNamespace(string? normalizedFilePath)
    {
        var segments = GetDirectorySegments(normalizedFilePath);
        return segments.Count == 0 ? GetGlobalNamespace() : EnsureNamespaceChain(segments);
    }

    private List<string> GetDirectorySegments(string? normalizedFilePath)
    {
        if (string.IsNullOrEmpty(normalizedFilePath) || string.IsNullOrEmpty(_sourceRoot))
        {
            return [];
        }

        if (!normalizedFilePath.StartsWith(_sourceRoot + "/", _pathComparison))
        {
            return [];
        }

        var relative = normalizedFilePath[(_sourceRoot.Length + 1)..];
        var lastSlash = relative.LastIndexOf('/');
        if (lastSlash <= 0)
        {
            return [];
        }

        var directoryPart = relative[..lastSlash];
        return directoryPart
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => segment is not ("." or ".."))
            .Select(Sanitize)
            .Where(segment => segment.Length > 0)
            .ToList();
    }

    private void RemoveEmptyNamespaces()
    {
        var referencedIds = _relationships.Keys.Select(k => k.TargetId).ToHashSet();

        var candidates = _elementsById.Values
            .Where(e => e.ElementType == CodeElementType.Namespace)
            .OrderByDescending(GetDepth)
            .ToList();

        foreach (var element in candidates)
        {
            if (element.Children.Count > 0 || element.Relationships.Count > 0 || referencedIds.Contains(element.Id))
            {
                continue;
            }

            element.Parent?.Children.Remove(element);
            _elementsById.Remove(element.Id);
        }

        return;

        static int GetDepth(CodeElement element)
        {
            var depth = 0;
            for (var current = element.Parent; current is not null; current = current.Parent)
            {
                depth++;
            }

            return depth;
        }
    }

    private bool MatchesSourceRoot(string? normalizedPath)
    {
        if (_sourceRoot is null)
        {
            return true;
        }

        if (string.IsNullOrEmpty(normalizedPath))
        {
            return false;
        }

        return normalizedPath.Equals(_sourceRoot, _pathComparison) ||
               normalizedPath.StartsWith(_sourceRoot + "/", _pathComparison);
    }

    private static string BuildElementName(string rawName, string templateArgs)
    {
        var combined = string.IsNullOrEmpty(templateArgs) ? rawName : rawName + templateArgs;
        var clean = Sanitize(combined);
        return clean.Length > 0 ? clean : "(anonymous)";
    }

    /// <summary>
    ///     Splits a clangd <c>Scope</c> like <c>"IP_3D::Box&lt;std::string&gt;::"</c> on top-level
    ///     <c>::</c> separators without cutting inside template arguments.
    /// </summary>
    internal static List<string> SplitScope(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return [];
        }

        var trimmed = scope.EndsWith("::", StringComparison.Ordinal) ? scope[..^2] : scope;
        var parts = new List<string>();
        var angleDepth = 0;
        var start = 0;

        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (ch == '<')
            {
                angleDepth++;
            }
            else if (ch == '>' && angleDepth > 0)
            {
                angleDepth--;
            }
            else if (angleDepth == 0 && ch == ':' && i + 1 < trimmed.Length && trimmed[i + 1] == ':')
            {
                AddSegment(parts, trimmed[start..i]);
                i++;
                start = i + 1;
            }
        }

        AddSegment(parts, trimmed[start..]);
        return parts;

        static void AddSegment(List<string> target, string raw)
        {
            var clean = Sanitize(raw);
            if (clean.Length > 0)
            {
                target.Add(clean);
            }
        }
    }

    /// <summary>
    ///     Strips all whitespace so names round-trip cleanly through the plain text graph format
    ///     (which splits fields on whitespace). Matches <c>DoxygenXmlConverter.Sanitize</c>.
    /// </summary>
    internal static string Sanitize(string value)
    {
        return string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
    }

    /// <summary>
    ///     Converts a clangd <c>file://</c> URI (POSIX or Windows) into a normalized forward-slash
    ///     path so Linux-produced YAML files can be filtered and converted on Windows without
    ///     <see cref="Path.GetFullPath(string)" /> prepending a local drive letter.
    /// </summary>
    internal static string? NormalizeFileUri(string? uriOrPath)
    {
        if (string.IsNullOrWhiteSpace(uriOrPath))
        {
            return null;
        }

        var value = uriOrPath.Trim();
        if (value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            value = value["file://".Length..];
            // Strip optional "localhost" authority: file://localhost/foo -> /foo
            if (value.StartsWith("localhost/", StringComparison.OrdinalIgnoreCase))
            {
                value = value["localhost".Length..];
            }

            try
            {
                value = Uri.UnescapeDataString(value);
            }
            catch (UriFormatException)
            {
                // Keep raw value if a percent sign is not a valid escape.
            }
        }

        value = value.Replace('\\', '/');

        // Windows file URIs have a leading slash before the drive letter: "/C:/foo" -> "C:/foo".
        if (value.Length >= 3 && value[0] == '/' && char.IsAsciiLetter(value[1]) && value[2] == ':')
        {
            value = value[1..];
        }

        return value;
    }

    public static string? NormalizeRootPrefix(string? sourceRoot)
    {
        var normalized = NormalizeFileUri(sourceRoot);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return normalized.TrimEnd('/');
    }

    private static bool IsWindowsDrivePath(string path)
    {
        return path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';
    }

    private static string ToDisplayPath(string normalizedPath)
    {
        return IsWindowsDrivePath(normalizedPath) ? normalizedPath.Replace('/', '\\') : normalizedPath;
    }

    private sealed record PreparedSymbol(
        ClangdSymbolRecord Symbol,
        List<string> ScopeParts,
        string ScopeKey,
        string? DeclPath,
        string? DefPath,
        string? PrimaryPath);

    private sealed record QtConnectCallSite(
        string ContainerId,
        string DisplayFilePath,
        int ZeroBasedLine,
        int ZeroBasedColumn,
        bool IsDisconnect);

    private sealed record RefMatch(string TargetId, SourceLocation Location);

    private sealed record ResolvedQtConnection(
        string ContainerId,
        string? SignalId,
        string? SlotId,
        bool IsDisconnect,
        SourceLocation CallSiteLocation);
}
