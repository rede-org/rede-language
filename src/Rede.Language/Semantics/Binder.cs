using System.Collections.Immutable;
using System.Text;
using Rede.Language.Analysis;
using Rede.Language.Diagnostics;
using Rede.Language.Ir;
using Rede.Language.Lexing;
using Rede.Language.Syntax;
using Rede.Language.Text;

namespace Rede.Language.Semantics;

/// <summary>A parsed document and where it came from (the application or a capability package).</summary>
internal sealed record BindingDocument(SyntaxTree Tree, IrOrigin Origin);

/// <summary>The declarations the binder produced for the whole program.</summary>
internal sealed record BoundDeclarations(
    ImmutableArray<IrDataType> Contexts,
    ImmutableArray<IrDataType> Records,
    ImmutableArray<IrOperation> Operations);

/// <summary>
/// Turns syntax into IR for the whole program at once: application code and capability declarations refer
/// to each other's names, in any order. Rule IDs refer to .dev/Language/Grammar.md.
/// </summary>
/// <remarks>
/// Passes:
/// <list type="number">
/// <item>Declare: collect every declared name (contexts, records, operations) into one set (G-NAME-1),
/// reporting duplicates.</item>
/// <item>Bind data types: take each description's types by matching names (G-DATA-2), pair them with the
/// data names (G-DATA-3) and check stand-in defaults (G-DATA-4).</item>
/// <item>Check records don't contain themselves (G-DATA-2).</item>
/// <item>Bind the values of qualifiers (G-QUAL-1), which can use each other.</item>
/// <item>Bind operations, each after its parent (G-OP-7): parameters from the description (G-OP-2), qualifications (G-OP-3) and logic:
/// <c>evaluate</c> (G-EVAL-1) of values (G-VAL-1) treated as contexts with <c>as</c> (G-VAL-2), one or several
/// together (G-VAL-3).</item>
/// <item>Check that the orders operations state don't contradict each other (G-OP-5).</item>
/// </list>
/// </remarks>
internal sealed class ProgramBinder(
    ImmutableArray<BindingDocument> documents,
    DiagnosticBag diagnostics)
{
    private readonly Dictionary<string, DeclaredSymbol> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<DataTypeSymbol, IrDataType> _boundTypes = [];
    private readonly Dictionary<string, DataTypeSymbol> _typesById = new(StringComparer.Ordinal);
    private readonly OperationOrder _order = new(diagnostics);

    /// <summary>G-QUAL-1: each type's qualifiers, by the key of their phrase.</summary>
    private readonly Dictionary<DataTypeSymbol, Dictionary<string, QualifierSymbol>> _qualifiers = [];

    /// <summary>G-QUAL-2: the reading that was chosen for words that have several. Null if more than one is valid.</summary>
    private readonly Dictionary<(SourceText Source, TextSpan Span), ExpressionSyntax?> _chosen = [];

    /// <summary>G-OP-7: the parent of every operation that says it has one. Null if that isn't valid.</summary>
    private readonly Dictionary<OperationSymbol, OperationSymbol?> _parents = [];

    /// <summary>Operations that their own capability gives children, and so aren't external (S-CAP-1).</summary>
    private readonly HashSet<OperationSymbol> _groups = [];

    /// <summary>G-OP-8: each operation's default child.</summary>
    private readonly Dictionary<OperationSymbol, OperationSymbol> _defaults = [];

    /// <summary>The contexts that an operation's logic and conditions can use, and its children's too. Null if they aren't known.</summary>
    private readonly Dictionary<OperationSymbol, ImmutableArray<IrParameter>?> _inputs = [];

    public BoundDeclarations Bind()
    {
        var (dataTypes, operations) = Declare();
        var matcher = new TypeNameMatcher(dataTypes);

        var recordUses = new Dictionary<DataTypeSymbol, List<DataTypeSymbol>>();
        foreach (var symbol in dataTypes)
        {
            var recordsUsed = new List<DataTypeSymbol>();
            _boundTypes[symbol] = BindDataType(symbol, matcher, recordsUsed);
            if (symbol.IsRecord)
            {
                recordUses[symbol] = recordsUsed;
            }
        }

        CheckRecordCycles(recordUses);

        BindQualifiers(dataTypes);
        BindParents(operations);
        var bound = new Dictionary<OperationSymbol, IrOperation>();
        foreach (var operation in ParentsFirst(operations))
        {
            bound[operation] = BindOperation(operation, matcher);
        }

        var boundOperations = operations.Select(o => bound[o]).ToImmutableArray();
        _order.Check();

        return new BoundDeclarations(
            [.. dataTypes.Where(t => !t.IsRecord).Select(t => _boundTypes[t])],
            [.. dataTypes.Where(t => t.IsRecord).Select(t => _boundTypes[t])],
            boundOperations);
    }

    // ---- Pass 1: declare ----

    private (List<DataTypeSymbol> DataTypes, List<OperationSymbol> Operations) Declare()
    {
        var dataTypes = new List<DataTypeSymbol>();
        var operations = new List<OperationSymbol>();
        foreach (var document in documents)
        {
            foreach (var declaration in document.Tree.Root.Declarations)
            {
                if (declaration.NameWords.IsEmpty)
                {
                    continue;
                }

                DeclaredSymbol symbol = declaration switch
                {
                    DataTypeDeclarationSyntax data => new DataTypeSymbol(declaration.Name, document.Origin, data, document.Tree),
                    OperationDeclarationSyntax operation => new OperationSymbol(declaration.Name, document.Origin, operation, document.Tree),
                    _ => throw new InvalidOperationException($"Unexpected declaration {declaration.GetType().Name}."),
                };

                if (RedeType.TryGetBuiltIn(symbol.Name, symbol.LanguageVersion, out _))
                {
                    diagnostics.Report(DiagnosticDescriptors.DuplicateName, symbol.NameLocation, symbol.Name, "a built-in type");
                    continue;
                }

                if (symbol is DataTypeSymbol && declaration is { Parent: { } parent, KindKeyword.IsMissing: false })
                {
                    var location = new SourceLocation(symbol.Source, parent.Span);
                    if (RequireFeature(LanguageFeature.OperationHierarchies, symbol.LanguageVersion, location))
                    {
                        diagnostics.Report(DiagnosticDescriptors.ParentOfData, location, symbol.Name, ((DataTypeSymbol)symbol).IsRecord ? "a record" : "a context");
                    }
                }

                if (symbol.LanguageVersion >= LanguageVersion.V0_2_0 && RedeType.ReservedNames.Contains(symbol.Name))
                {
                    diagnostics.Report(DiagnosticDescriptors.ReservedTypeName, symbol.NameLocation, symbol.Name);
                }

                if (_byName.TryGetValue(symbol.Name, out var existing))
                {
                    diagnostics.Report(DiagnosticDescriptors.DuplicateName, symbol.NameLocation, symbol.Name, $"at {existing.NameLocation}");
                    continue;
                }

                _byName.Add(symbol.Name, symbol);
                switch (symbol)
                {
                    case DataTypeSymbol data:
                        dataTypes.Add(data);
                        _typesById[data.Id.ToString()] = data;
                        break;
                    case OperationSymbol operation:
                        operations.Add(operation);
                        break;
                }
            }
        }

        return (dataTypes, operations);
    }

    // ---- Shared: types named in a description (G-DATA-2) ----

    private readonly record struct FoundType(RedeType Type, SourceLocation Location);

    /// <summary>
    /// The types named in a description, in order. <paramref name="contextsOnly"/> is true for operations
    /// (parameters must be contexts) and false for data types (whose data can't be contexts).
    /// </summary>
    private List<FoundType> FindTypes(
        DeclaredSymbol symbol, TypeNameMatcher matcher, bool contextsOnly,
        List<IrSymbolId> dependsOn, List<DataTypeSymbol>? recordsUsed)
    {
        var types = new List<FoundType>();
        foreach (var match in matcher.FindTypeNames(symbol.DeclarationSyntax.Description))
        {
            var location = new SourceLocation(symbol.Source, match.Span);

            // Every declared type named here is a dependency, even one named in error: if it changes
            // (e.g. a context into a record), this declaration's result changes too.
            if (match.Target is DataTypeSymbol referenced && !dependsOn.Contains(referenced.Id))
            {
                dependsOn.Add(referenced.Id);
            }

            switch (match.Target)
            {
                case DataTypeSymbol { IsRecord: false } context when contextsOnly:
                    types.Add(new FoundType(context.Type, location));
                    break;
                case DataTypeSymbol { IsRecord: false } context:
                    diagnostics.Report(DiagnosticDescriptors.ContextAsData, location, context.Name);
                    types.Add(new FoundType(RedeType.Error, location));
                    break;
                case DataTypeSymbol record when contextsOnly:
                    diagnostics.Report(DiagnosticDescriptors.ContextRequired, location, record.Name, "a record", "a context");
                    types.Add(new FoundType(RedeType.Error, location));
                    break;
                case DataTypeSymbol record:
                    recordsUsed?.Add(record);
                    types.Add(new FoundType(record.Type, location));
                    break;
                case RedeType builtIn when !builtIn.IsBuiltInSince(symbol.LanguageVersion):
                    break;
                case RedeType builtIn when contextsOnly:
                    diagnostics.Report(DiagnosticDescriptors.ContextRequired, location, builtIn.Name, Describe(builtIn), "a context");
                    types.Add(new FoundType(RedeType.Error, location));
                    break;
                case RedeType builtIn:
                    types.Add(new FoundType(builtIn, location));
                    break;
                case string reserved when symbol.LanguageVersion >= LanguageVersion.V0_2_0: // G-NAME-2
                    diagnostics.Report(DiagnosticDescriptors.ReservedTypeUsed, location, reserved);
                    types.Add(new FoundType(RedeType.Error, location));
                    break;
            }
        }

        return types;
    }

    // ---- Pass 2: bind each context or record ----

    private IrDataType BindDataType(DataTypeSymbol symbol, TypeNameMatcher matcher, List<DataTypeSymbol> recordsUsed)
    {
        var syntax = symbol.Syntax;
        var source = symbol.Source;
        var dependsOn = new List<IrSymbolId>();
        var types = FindTypes(symbol, matcher, contextsOnly: false, dependsOn, recordsUsed);

        var fields = ImmutableArray.CreateBuilder<IrField>();
        var names = syntax.DataNames;
        if (names.IsEmpty)
        {
            // An unnamed single type is the declaration's primary value (an adaptation of that type).
            if (types.Count == 1)
            {
                fields.Add(Field("itself", types[0].Type, isPrimary: true, standIn: null, types[0].Location, types[0].Location, symbol));
            }
            else if (types.Count > 1)
            {
                ReportCountMismatch(symbol, types, "no data values");
            }
        }
        else
        {
            if (names.Length != types.Count)
            {
                ReportCountMismatch(symbol, types, $"{names.Length} data value(s)");
            }

            var seenItself = false;
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < names.Length; i++)
            {
                var dataName = names[i];
                if (dataName.Name.IsMissing)
                {
                    continue;
                }

                var nameLocation = new SourceLocation(source, dataName.Name.Span);
                if (dataName.IsItself)
                {
                    if (seenItself)
                    {
                        diagnostics.Report(DiagnosticDescriptors.DuplicateItself, nameLocation);
                    }

                    seenItself = true;
                }
                else if (!seenNames.Add(dataName.Name.Text))
                {
                    diagnostics.Report(DiagnosticDescriptors.DuplicateValueName, nameLocation, dataName.Name.Text, symbol.Name);
                }

                var type = i < types.Count ? types[i].Type : RedeType.Error;
                SourceLocation? typeLocation = i < types.Count ? types[i].Location : null;
                fields.Add(Field(dataName.Name.Text, type, dataName.IsItself, dataName.StandIn, nameLocation, typeLocation, symbol));
            }
        }

        return new IrDataType(
            symbol.Id,
            symbol.IsRecord ? IrDataTypeKind.Record : IrDataTypeKind.Context,
            NormalizeDescription(syntax.Description),
            fields.ToImmutable(),
            [.. dependsOn],
            new SourceLocation(source, syntax.Span));
    }

    private void ReportCountMismatch(DeclaredSymbol symbol, List<FoundType> types, string named) =>
        ReportCountMismatch(symbol.Name, symbol.NameLocation, types, named);

    private void ReportCountMismatch(string name, SourceLocation location, List<FoundType> types, string named)
    {
        var typeList = types.Count == 0 ? "" : $" ({string.Join(", ", types.Select(t => DisplayName(t.Type)))})";
        diagnostics.Report(DiagnosticDescriptors.CountMismatch, location, name, types.Count, typeList, named);
    }

    /// <summary>G-DATA-4: builds a field with its effective default, checking any stand-in against the type.</summary>
    private IrField Field(
        string name,
        RedeType type,
        bool isPrimary,
        StandInSyntax? standIn,
        SourceLocation nameLocation,
        SourceLocation? typeLocation,
        DataTypeSymbol symbol)
    {
        IrLiteral? defaultValue = type.BuiltInDefault is { } builtIn ? new IrLiteral(type, builtIn, null) : null;
        var isExplicit = false;

        if (standIn is not null && !standIn.Value.IsMissing && !type.IsError)
        {
            var location = new SourceLocation(symbol.Source, standIn.Span);
            object? value = standIn.Value.Kind switch
            {
                TokenKind.String when type == RedeType.String => (string)standIn.Value.Value!,
                TokenKind.TrueKeyword or TokenKind.FalseKeyword when type == RedeType.Bool => standIn.Value.Kind == TokenKind.TrueKeyword,
                TokenKind.Number when type == RedeType.Num => Number(standIn.Value, standIn.Minus is not null),
                _ => null,
            };

            if (standIn.Value.Kind is TokenKind.TrueKeyword or TokenKind.FalseKeyword && !RequireFeature(LanguageFeature.BoolValues, symbol.LanguageVersion, location))
            {
                // Reported.
            }
            else if (value is RedeNumber && !RequireDecimals(standIn.Value, symbol.LanguageVersion, location))
            {
                // Reported. The type's own default takes its place.
            }
            else if (value is not null)
            {
                defaultValue = new IrLiteral(type, value, location);
                isExplicit = true;
            }
            else
            {
                diagnostics.Report(DiagnosticDescriptors.InvalidStandIn, location, standIn.ValueText, name, Describe(type));
            }
        }

        return new IrField(name, type, isPrimary, defaultValue, isExplicit, nameLocation, typeLocation);
    }

    private static RedeNumber Number(Token literal, bool isNegative)
    {
        var number = (RedeNumber)literal.Value!;
        return isNegative ? number.Negate() : number;
    }

    /// <summary>G-LEX-3: a number can have a decimal point since 0.2.0.</summary>
    private bool RequireDecimals(Token literal, LanguageVersion version, SourceLocation location) =>
        !literal.Text.Contains('.') || RequireFeature(LanguageFeature.Decimals, version, location);

    /// <summary>Whether <paramref name="version"/> has <paramref name="feature"/>. Reports RL9002 if it doesn't.</summary>
    private bool RequireFeature(LanguageFeature feature, LanguageVersion version, SourceLocation location)
    {
        if (LanguageFeatures.IsAvailable(feature, version))
        {
            return true;
        }

        diagnostics.Report(
            DiagnosticDescriptors.FeatureNotAvailable, location, LanguageFeatures.DisplayName(feature), LanguageFeatures.RequiredVersion(feature));
        return false;
    }

    // ---- Pass 4: bind the values of qualifiers ----

    /// <summary>G-QUAL-1: a declared qualifier of a context or record.</summary>
    private sealed record QualifierSymbol(DataTypeSymbol Type, QualifierSyntax Syntax, QualifierPhrase Phrase, ImmutableArray<IrParameter> Parameters)
    {
        public SourceLocation Location => new(Type.Source, TextSpan.FromBounds(Syntax.ThisKeyword.Span.Start, Syntax.Words[^1].Span.End));
    }

    private void BindQualifiers(List<DataTypeSymbol> dataTypes)
    {
        // All are declared first, because they can use each other in any order.
        foreach (var type in dataTypes)
        {
            foreach (var syntax in type.Syntax.Qualifiers)
            {
                var location = new SourceLocation(type.Source, syntax.Span);
                if (!RequireFeature(LanguageFeature.Qualifiers, type.LanguageVersion, location) || syntax.Phrase is not { } phrase)
                {
                    continue;
                }

                var declared = _qualifiers.TryGetValue(type, out var existing) ? existing : _qualifiers[type] = new(StringComparer.Ordinal);
                var symbol = new QualifierSymbol(type, syntax, phrase, BindQualifierParameters(type, syntax, phrase));
                if (!declared.TryAdd(phrase.Key, symbol))
                {
                    diagnostics.Report(DiagnosticDescriptors.DuplicateQualifier, symbol.Location, type.Name, declared[phrase.Key].Phrase, declared[phrase.Key].Location);
                }
            }
        }

        var uses = new Dictionary<QualifierSymbol, List<QualifierSymbol>>();
        foreach (var type in dataTypes.Where(t => !t.Syntax.Members.IsEmpty))
        {
            var bound = ImmutableArray.CreateBuilder<IrQualifier>();
            var dependsOn = _boundTypes[type].DependsOn.ToList();
            foreach (var symbol in _qualifiers.TryGetValue(type, out var declared) ? declared.Values.ToList() : [])
            {
                dependsOn.AddRange(symbol.Parameters.Where(p => _typesById.ContainsKey(p.Type.Name)).Select(p => _typesById[p.Type.Name].Id).Distinct().Except(dependsOn).ToList());
                var scope = new LogicScope(type.Source, type.LanguageVersion, type.Name, symbol.Parameters, dependsOn) { This = type };
                var value = BindExpression(symbol.Syntax.Value, scope);
                uses[symbol] = [.. scope.UsedQualifiers.Distinct()];
                if (!value.Type.IsError && !IsBool(value.Type))
                {
                    diagnostics.Report(DiagnosticDescriptors.QualifierNotABool, new SourceLocation(type.Source, symbol.Syntax.Value.Span), symbol.Phrase, Describe(value.Type));
                }

                bound.Add(new IrQualifier(symbol.Phrase.Text, symbol.Parameters, ReadPrimary(value, RedeType.Bool), new SourceLocation(type.Source, symbol.Syntax.Span)));
            }

            _boundTypes[type] = _boundTypes[type] with { Qualifiers = bound.ToImmutable(), Rules = BindRules(type, dependsOn), DependsOn = [.. dependsOn.Where(id => id != type.Id)] };
        }

        foreach (var (start, path) in Cycles.Find(uses))
        {
            var chain = string.Join(" → ", path.Prepend(start).Select(q => path.TrueForAll(other => other.Type == start.Type) ? $"'{q.Phrase}'" : $"'{q.Phrase}' of '{q.Type.Name}'"));
            diagnostics.Report(DiagnosticDescriptors.RecursiveQualifier, start.Location, start.Phrase, start.Type.Name, chain);
        }
    }

    /// <summary>G-RULE-1: what a context says always holds for it.</summary>
    private ImmutableArray<IrRule> BindRules(DataTypeSymbol type, List<IrSymbolId> dependsOn)
    {
        var rules = ImmutableArray.CreateBuilder<IrRule>();
        foreach (var syntax in type.Syntax.Rules)
        {
            var location = new SourceLocation(type.Source, TextSpan.FromBounds(syntax.AlwaysKeyword.Span.Start, syntax.Span.End));
            if (!RequireFeature(LanguageFeature.Rules, type.LanguageVersion, location))
            {
                continue;
            }

            if (type.IsRecord)
            {
                diagnostics.Report(DiagnosticDescriptors.RuleOfRecord, location, type.Name);
            }
            else if (BindHolding(syntax.Value, new LogicScope(type.Source, type.LanguageVersion, type.Name, [], dependsOn) { This = type }) is { } value)
            {
                rules.Add(new IrRule(value, location));
            }
        }

        return rules.ToImmutable();
    }

    /// <summary>G-QUAL-1: the names after the ':' belong to the types in the phrase, in order.</summary>
    private ImmutableArray<IrParameter> BindQualifierParameters(DataTypeSymbol symbol, QualifierSyntax syntax, QualifierPhrase phrase)
    {
        var types = new List<FoundType>();
        var position = 0;
        foreach (var part in phrase.Parts)
        {
            if (part.IsType)
            {
                var location = new SourceLocation(symbol.Source, TextSpan.FromBounds(syntax.Words[position].Span.Start, syntax.Words[position + part.Length - 1].Span.End));
                var type = FindType(part.Text, symbol.LanguageVersion);
                if (type is null && RedeType.ReservedNames.Contains(part.Text))
                {
                    diagnostics.Report(DiagnosticDescriptors.ReservedTypeUsed, location, part.Text);
                }

                types.Add(new FoundType(type ?? RedeType.Error, location));
            }

            position += part.Length;
        }

        if (types.Count != syntax.Names.Length && !syntax.Names.Any(n => n.IsMissing))
        {
            ReportCountMismatch($"this {phrase}", new SourceLocation(symbol.Source, TextSpan.FromBounds(syntax.ThisKeyword.Span.Start, syntax.Words[^1].Span.End)), types,
                syntax.Names.IsEmpty ? "no values" : $"{syntax.Names.Length} value(s)");
        }

        var parameters = ImmutableArray.CreateBuilder<IrParameter>();
        foreach (var (name, i) in syntax.Names.Select((n, i) => (n, i)).Where(n => !n.n.IsMissing))
        {
            var location = new SourceLocation(symbol.Source, name.Span);
            if (parameters.Any(p => p.Name == name.Text))
            {
                diagnostics.Report(DiagnosticDescriptors.DuplicateValueName, location, name.Text, $"this {phrase}");
            }

            parameters.Add(new IrParameter(name.Text, i < types.Count ? types[i].Type : RedeType.Error, location, i < types.Count ? types[i].Location : null));
        }

        return parameters.ToImmutable();
    }

    /// <summary>G-QUAL-2: the qualifier comes from the value's own type, or else from the type of its primary value.</summary>
    private IrExpression BindQualifierUse(QualifierUseSyntax use, SourceLocation location, LogicScope scope)
    {
        var value = BindExpression(use.Value, scope);
        var arguments = use.Arguments.Select(a => BindExpression(a, scope)).ToList();
        if (value.Type.IsError)
        {
            return new IrErrorExpression(location);
        }

        if (QualifiersOf(value.Type).GetValueOrDefault(use.Phrase.Key) is not { } qualifier)
        {
            if (PrimaryOf(value.Type) is not { } primary || QualifiersOf(primary.Type).GetValueOrDefault(use.Phrase.Key) is not { } inner)
            {
                ReportUnknownQualifier(value.Type, use.Words, scope);
                return new IrErrorExpression(location);
            }

            (qualifier, value) = (inner, new IrRead(value, primary.Name, primary.Type, value.Location));
        }

        if (!scope.DependsOn.Contains(qualifier.Type.Id))
        {
            scope.DependsOn.Add(qualifier.Type.Id);
        }

        scope.UsedQualifiers.Add(qualifier);
        var types = qualifier.Parameters.Select(p => p.Type).ToList();
        var suited = arguments.Select((a, i) => i < types.Count ? Suit(a, types[i], $"{qualifier.Parameters[i].Name}' of 'this {qualifier.Phrase}") : a).ToImmutableArray();
        return new IrQualifierUse(qualifier.Type.Id, qualifier.Phrase.Text, suited, value, location);
    }

    private Dictionary<string, QualifierSymbol> QualifiersOf(RedeType type) =>
        _typesById.TryGetValue(type.Name, out var symbol) && _qualifiers.TryGetValue(symbol, out var qualifiers) ? qualifiers : [];

    private static string OnOneLine(string code) => string.Join(' ', code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>What can be asked of a value of this type.</summary>
    private List<string> PhrasesOf(RedeType type) =>
        [.. QualifiersOf(type).Values.Concat(PrimaryOf(type) is { } primary ? QualifiersOf(primary.Type).Values : []).DistinctBy(q => q.Phrase.Key).Select(q => q.Phrase.Text)];

    private void ReportUnknownQualifier(RedeType type, ImmutableArray<Token> words, LogicScope scope)
    {
        if (type.IsError)
        {
            return;
        }

        const int Shown = 3;
        var span = TextSpan.FromBounds(words[0].Span.Start, words[^1].Span.End);
        var written = OnOneLine(scope.Source.ToString(span));
        var known = PhrasesOf(type).OrderBy(p => p.Split(' ')[0] == words[0].Text ? 0 : 1).ToList();
        var hint = Spelling.Hint(written, known);
        if (hint == ".")
        {
            hint = known.Count == 0 ? "; use '=' to compare values."
                : $"; it has {string.Join(", ", known.Take(Shown).Select(k => $"'{k}'"))}{(known.Count > Shown ? " and others" : "")}.";
        }

        diagnostics.Report(DiagnosticDescriptors.UnknownQualifier, new SourceLocation(scope.Source, span), Capitalize(Describe(type)), written, hint);
    }

    /// <summary>
    /// G-QUAL-2: the only reading that is valid here. If none is, the one whose mistake is the most helpful to report. Null if
    /// several are valid, which is reported.
    /// </summary>
    private ExpressionSyntax? Choose(AmbiguousExpressionSyntax ambiguous, LogicScope scope)
    {
        var key = (scope.Source, ambiguous.Span);
        if (!_chosen.TryGetValue(key, out var chosen))
        {
            var valid = ambiguous.Readings.Where(r => IsValid(r, scope)).ToList();
            chosen = valid switch
            {
                [var only] => only,
                [] => ambiguous.Readings.FirstOrDefault(r => r is QualifierUseSyntax use && IsValid(use.Value, scope)) ?? ambiguous.Readings[^1],
                _ => null,
            };
            _chosen.Add(key, chosen);
        }

        if (chosen is null)
        {
            var use = ambiguous.Readings.OfType<QualifierUseSyntax>().First(r => IsValid(r, scope));
            diagnostics.Report(DiagnosticDescriptors.AmbiguousQualifier, new SourceLocation(scope.Source, ambiguous.Span),
                ambiguous.Readings.Count(r => IsValid(r, scope)), OnOneLine(scope.Source.ToString(use.Value.Span)), OnOneLine(scope.Source.ToString(TextSpan.FromBounds(use.Words[0].Span.Start, use.Words[^1].Span.End))));
        }

        return chosen;
    }

    /// <summary>Whether this can be bound without a mistake. Nothing remains of trying it.</summary>
    private bool IsValid(ExpressionSyntax expression, LogicScope scope)
    {
        var (outer, dependsOn, uses) = (diagnostics, scope.DependsOn.Count, scope.UsedQualifiers.Count);
        var unknownNames = scope.UnknownNames.ToList();
        var used = scope.Names.Values.Where(n => n.IsUsed).ToHashSet();
        diagnostics = [];

        var isValid = !BindExpression(expression, scope).Type.IsError && !diagnostics.HasErrors;

        diagnostics = outer;
        scope.DependsOn.RemoveRange(dependsOn, scope.DependsOn.Count - dependsOn);
        scope.UsedQualifiers.RemoveRange(uses, scope.UsedQualifiers.Count - uses);
        scope.UnknownNames.IntersectWith(unknownNames);
        foreach (var name in scope.Names.Values)
        {
            name.IsUsed = used.Contains(name);
        }

        return isValid;
    }

    // ---- Pass 5: bind each operation, after its parent ----

    /// <summary>G-OP-7: finds the parent of every child.</summary>
    private void BindParents(List<OperationSymbol> operations)
    {
        foreach (var symbol in operations)
        {
            if (symbol.Syntax.Parent is not { } parent)
            {
                continue;
            }

            _parents[symbol] = null;
            var location = new SourceLocation(symbol.Source, parent.Span);
            if (!RequireFeature(LanguageFeature.OperationHierarchies, symbol.LanguageVersion, location))
            {
                continue;
            }

            if (parent.Names.Length > 1)
            {
                diagnostics.Report(DiagnosticDescriptors.SeveralParents, location, symbol.Name);
                continue;
            }

            _parents[symbol] = BindOperationName(parent.Names[0], symbol, []);
        }

        var next = operations.ToDictionary(o => o, o => _parents.GetValueOrDefault(o) is { } parent ? new List<OperationSymbol> { parent } : []);
        foreach (var (start, path) in Cycles.Find(next))
        {
            diagnostics.Report(DiagnosticDescriptors.RecursiveParent, new SourceLocation(start.Source, start.Syntax.Parent!.Span), start.Name,
                string.Join(", which is a child of ", path.Select(o => $"'{o.Name}'")));
            foreach (var symbol in path)
            {
                _parents[symbol] = null;
            }
        }

        _groups.UnionWith(_parents.Where(p => p.Key.Origin == p.Value?.Origin).Select(p => p.Value!));
    }

    /// <summary>The operations in an order that has every parent before its children.</summary>
    private IEnumerable<OperationSymbol> ParentsFirst(List<OperationSymbol> operations)
    {
        var done = new HashSet<OperationSymbol>();
        var line = new Stack<OperationSymbol>();
        foreach (var operation in operations)
        {
            for (var next = operation; next is not null && done.Add(next); next = _parents.GetValueOrDefault(next))
            {
                line.Push(next);
            }

            while (line.TryPop(out var next))
            {
                yield return next;
            }
        }
    }

    private IrOperation BindOperation(OperationSymbol symbol, TypeNameMatcher matcher)
    {
        var syntax = symbol.Syntax;
        var source = symbol.Source;
        var dependsOn = new List<IrSymbolId>();
        var isChild = _parents.TryGetValue(symbol, out var parent);
        if (parent is not null)
        {
            dependsOn.Add(parent.Id);
        }

        // G-OP-2: the description's types are the parameters' types, in order; they must be contexts. A child has no
        // parameters, so its description is only prose (G-OP-7).
        var types = isChild && syntax.Parameters is null ? [] : FindTypes(symbol, matcher, contextsOnly: true, dependsOn, recordsUsed: null);
        var names = syntax.Parameters?.Names ?? [];
        var hasCondition = syntax.Parameters is not null || !syntax.Qualifications.IsEmpty;
        if (names.Length != types.Count && hasCondition) // without a condition, the parser already reported it (RL1011)
        {
            ReportCountMismatch(symbol, types, names.Length == 0 ? "no parameters" : $"{names.Length} parameter(s)");
        }

        var parameters = ImmutableArray.CreateBuilder<IrParameter>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < names.Length; i++)
        {
            if (names[i].IsMissing)
            {
                continue;
            }

            var location = new SourceLocation(source, names[i].Span);
            if (!seenNames.Add(names[i].Text))
            {
                diagnostics.Report(DiagnosticDescriptors.DuplicateValueName, location, names[i].Text, symbol.Name);
            }

            parameters.Add(new IrParameter(
                names[i].Text,
                i < types.Count ? types[i].Type : RedeType.Error,
                location,
                i < types.Count ? types[i].Location : null));
        }

        ImmutableArray<IrParameter>? inputs = !isChild ? parameters.ToImmutable()
            : parent is not null && _inputs[parent] is { } inherited ? [.. parameters, .. inherited]
            : null;
        _inputs[symbol] = inputs;
        var scope = new LogicScope(source, symbol.LanguageVersion, symbol.Name, inputs ?? parameters.ToImmutable(), dependsOn) { HasUnknownInputs = inputs is null };

        // G-OP-3, G-OP-4: qualifications.
        var qualifications = ImmutableArray.CreateBuilder<IrQualification>();
        if (parent is not null)
        {
            qualifications.Add(new IrChildOf(parent.Id, new SourceLocation(source, syntax.Parent!.Span)));
            if (syntax.Parameters is not null)
            {
                diagnostics.Report(DiagnosticDescriptors.ChildDecidesItself, new SourceLocation(source, syntax.Parameters.Span), symbol.Name, parent.Name,
                    $"require contexts of its own; it can use those of '{parent.Name}'");
            }
        }

        var ordering = ImmutableArray.CreateBuilder<IrOrdering>();
        var boundDefault = BindDefault(symbol, isChild, parent);
        if (boundDefault is not null)
        {
            qualifications.Add(boundDefault);
        }

        foreach (var qualification in boundDefault is not null ? [] : syntax.Qualifications)
        {
            var location = new SourceLocation(source, qualification.Span);
            if (qualification is WhenInitializedSyntax { WhenKeyword.IsMissing: false, InitializedKeyword.IsMissing: false })
            {
                if (isChild)
                {
                    if (parent is not null)
                    {
                        diagnostics.Report(DiagnosticDescriptors.ChildDecidesItself, location, symbol.Name, parent.Name, "be 'when initialized'");
                    }

                    continue;
                }

                // S-INIT-2: each type can be given once. Saying 'when initialized' again isn't another mistake.
                if (syntax.Parameters is not null && !qualifications.Any(q => q is IrWhenInitialized)
                    && RequireFeature(LanguageFeature.StartingWithContexts, scope.LanguageVersion, location)
                    && parameters.Where(p => !p.Type.IsError).GroupBy(p => p.Type).FirstOrDefault(g => g.Count() > 1) is { } repeated)
                {
                    diagnostics.Report(DiagnosticDescriptors.RepeatedStartupType, location, symbol.Name, _typesById[repeated.Key.Name].Name);
                }

                qualifications.Add(new IrWhenInitialized(location));
            }
            else if (qualification is WhenConditionSyntax condition && BindCondition(condition, location, scope) is { } bound)
            {
                qualifications.Add(bound);
            }
            else if (qualification is VerifySyntax verify)
            {
                if (RequireFeature(LanguageFeature.Rules, scope.LanguageVersion, location) && BindHolding(verify.Value, scope) is { } value)
                {
                    qualifications.Add(new IrVerify(value, location));
                }
            }
            else if (qualification is DependenceSyntax dependence && BindDependence(dependence, location, symbol, dependsOn) is { } boundDependence)
            {
                qualifications.Add(boundDependence);
            }
            else if (qualification is OrderSyntax order && BindOrder(order, location, symbol, dependsOn) is { } boundOrder)
            {
                ordering.Add(boundOrder);
            }
        }

        // G-OP-1: the rest says for which contexts or when an operation occurs, so it needs contexts or a start.
        if (!isChild && syntax.Parameters is null && types.Count == 0 && qualifications.Count + ordering.Count > 0 && qualifications.All(q => q is IrCondition or IrHolds or IrVerify or IrDependence))
        {
            diagnostics.Report(DiagnosticDescriptors.ExpectedEvaluationCondition, new SourceLocation(source, syntax.Qualifications[0].Span),
                qualifications.Any(q => q is IrCondition or IrHolds) ? "only a condition" : qualifications.Any(q => q is IrVerify) ? "only what it must verify" : qualifications.Count > 0 ? "only a dependence on another operation" : "only an order");
        }

        _order.Add(symbol, parent, isChild ? (parent is null ? null : $"child of {parent.Id}")
            : ReasonOf(symbol, [.. parameters], qualifications.Any(q => q is IrWhenInitialized)));

        // The logic.
        var body = ImmutableArray.CreateBuilder<IrStatement>();
        foreach (var statement in syntax.Statements)
        {
            switch (statement)
            {
                case EvaluateStatementSyntax { EvaluateKeyword.IsMissing: false } evaluate:
                    body.Add(BindEvaluate(evaluate, scope));
                    break;

                case EvaluateNamedStatementSyntax evaluate:
                    body.AddRange(BindEvaluateNamed(evaluate, scope));
                    break;

                case ChangeStatementSyntax change when BindChange(change, scope) is { } bound:
                    body.Add(bound);
                    break;
            }
        }

        // G-IS-2: a name that nothing uses is probably a misspelling of another.
        foreach (var name in scope.Names.Values.Where(n => !n.IsUsed && !n.Type.IsError && !scope.HasUnknownInputs))
        {
            diagnostics.Report(DiagnosticDescriptors.UnusedName, name.Location, name.Name);
        }

        return new IrOperation(
            symbol.Id,
            NormalizeDescription(syntax.Description),
            parameters.ToImmutable(),
            qualifications.ToImmutable(),
            ordering.ToImmutable(),
            body.ToImmutable(),
            IsExternal: !symbol.Origin.IsApplication && !syntax.HasLogic && !_groups.Contains(symbol),
            [.. dependsOn],
            new SourceLocation(source, syntax.Span));
    }

    /// <summary>
    /// What an operation occurs for. Two operations that have this in common can occur for the same reason (G-OP-5). Null if it
    /// isn't known, because of a mistake.
    /// </summary>
    private static string? ReasonOf(OperationSymbol symbol, List<IrParameter> parameters, bool isAtStart) =>
        isAtStart ? "initialized"
        : parameters.Count == 0 || parameters.Any(p => p.Type.IsError) || parameters.Count != symbol.Syntax.Parameters!.Names.Length ? null
        : string.Join(", ", parameters.Select(p => p.Type.Name).Order(StringComparer.Ordinal));

    /// <summary>G-OP-5: an order, compared with another operation or all others. Null if the name isn't valid, which is reported.</summary>
    private IrOrdering? BindOrder(OrderSyntax order, SourceLocation location, OperationSymbol symbol, List<IrSymbolId> dependsOn)
    {
        if (!RequireFeature(LanguageFeature.OrderingOperations, symbol.LanguageVersion, location))
        {
            return null;
        }

        var isBefore = order.Keyword.Kind == TokenKind.BeforeKeyword;
        if (order.Name is null)
        {
            _order.AddEnd(symbol, isBefore, location);
            return new IrOrdering(isBefore ? IrOrderingRelation.BeforeAll : IrOrderingRelation.AfterAll, null, location);
        }

        if (BindOperationName(order.Name, symbol, dependsOn) is not { } other)
        {
            return null;
        }

        _order.Add(symbol, other, isBefore, location);
        return new IrOrdering(isBefore ? IrOrderingRelation.Before : IrOrderingRelation.After, other.Id, location);
    }

    /// <summary>
    /// G-OP-8: what makes the operation its parent's default. Nothing else can qualify it then. Null if it isn't one, or if this
    /// language version doesn't have defaults.
    /// </summary>
    private IrDefault? BindDefault(OperationSymbol symbol, bool isChild, OperationSymbol? parent)
    {
        if (symbol.Syntax.Qualifications.OfType<DefaultSyntax>().FirstOrDefault() is not { } syntax)
        {
            return null;
        }

        var location = new SourceLocation(symbol.Source, syntax.Span);
        if (!RequireFeature(LanguageFeature.DefaultOperations, symbol.LanguageVersion, location))
        {
            return null;
        }

        if (symbol.Syntax.Qualifications.FirstOrDefault(q => q != syntax) is { } other)
        {
            diagnostics.Report(DiagnosticDescriptors.DefaultStandsAlone, new SourceLocation(symbol.Source, other.Span), symbol.Name);
        }

        if (!isChild)
        {
            diagnostics.Report(DiagnosticDescriptors.DefaultWithoutParent, location, symbol.Name);
        }
        else if (parent is not null && !_defaults.TryAdd(parent, symbol))
        {
            var first = _defaults[parent];
            diagnostics.Report(DiagnosticDescriptors.SeveralDefaults, location, parent.Name, first.Name, new SourceLocation(first.Source, first.Syntax.NameSpan));
        }

        _order.AddDefault(symbol);
        return new IrDefault(location);
    }

    /// <summary>G-OP-6: what another operation's turn must have come to. Null if the name isn't valid, which is reported.</summary>
    private IrDependence? BindDependence(DependenceSyntax dependence, SourceLocation location, OperationSymbol symbol, List<IrSymbolId> dependsOn)
    {
        if (!RequireFeature(LanguageFeature.DependingOnOperations, symbol.LanguageVersion, location)
            || BindOperationName(dependence.Name, symbol, dependsOn) is not { } other)
        {
            return null;
        }

        var isNegated = dependence.Keyword.Kind == TokenKind.WithoutKeyword;
        _order.AddDependence(symbol, other, isNegated, location);
        return new IrDependence(isNegated, other.Id, location);
    }

    /// <summary>The operation with this name, which <paramref name="symbol"/> then depends on. Null if there is none, which is reported.</summary>
    private OperationSymbol? BindOperationName(NameSyntax name, OperationSymbol symbol, List<IrSymbolId> dependsOn)
    {
        if (name.IsMissing)
        {
            return null;
        }

        var location = new SourceLocation(symbol.Source, name.Span);
        switch (_byName.GetValueOrDefault(name.Text))
        {
            case OperationSymbol operation:
                if (!dependsOn.Contains(operation.Id))
                {
                    dependsOn.Add(operation.Id);
                }

                return operation;

            case DataTypeSymbol type:
                diagnostics.Report(DiagnosticDescriptors.ContextRequired, location, name.Text, type.IsRecord ? "a record" : "a context", "an operation");
                return null;

            default:
                diagnostics.Report(DiagnosticDescriptors.UnknownName, location, "operation", name.Text,
                    Spelling.Hint(name.Text, _byName.Values.OfType<OperationSymbol>().Select(o => o.Name)));
                return null;
        }
    }

    /// <summary>What an operation's logic is bound with: its source and language version, its name, its input contexts, and what it depends on so far.</summary>
    private sealed record LogicScope(
        SourceText Source, LanguageVersion LanguageVersion, string Operation, IReadOnlyList<IrParameter> Parameters, List<IrSymbolId> DependsOn)
    {
        /// <summary>G-IS-2: the values the operation has named so far.</summary>
        public Dictionary<string, NamedValue> Names { get; } = new(StringComparer.Ordinal);

        /// <summary>Names that were used without existing. One that is given later was used too early, and isn't also unused.</summary>
        public HashSet<string> UnknownNames { get; } = new(StringComparer.Ordinal);

        /// <summary>G-QUAL-1, G-RULE-1: what <c>this</c> is, in the value of a qualifier or a rule. Null in an operation.</summary>
        public DataTypeSymbol? This { get; init; }

        /// <summary>G-QUAL-2: the qualifiers that were used so far.</summary>
        public List<QualifierSymbol> UsedQualifiers { get; } = [];

        /// <summary>What a name can be here, for messages about one that isn't.</summary>
        public string KnownNames => This is null
            ? $"an input context of '{Operation}', a name given earlier in its logic"
            : Parameters.Count == 0 ? "a name that can be used here" : "one of the values that this qualifier is given";

        /// <summary>Whether this is one of the operation's own names: an input context or a named value.</summary>
        public bool HasName(string name) => Names.ContainsKey(name) || Parameters.Any(p => p.Name == name);

        /// <summary>Whether the operation's parent isn't known, and so neither are all of its inputs. A name that doesn't exist may be one of them.</summary>
        public bool HasUnknownInputs { get; init; }

        /// <summary>G-IS-1: what <c>itself</c> is in the value that is being bound; null where it means nothing.</summary>
        public IrExpression? Itself { get; init; }
    }

    /// <summary>G-IS-2: a value that an operation has named.</summary>
    private sealed class NamedValue(string name, RedeType type, SourceLocation location)
    {
        public string Name { get; } = name;
        public RedeType Type { get; } = type;
        public SourceLocation Location { get; } = location;
        public bool IsUsed { get; set; }
    }

    /// <summary>G-IS-2: <c>evaluate name is value</c>, which is the same as naming a context and then evaluating it.</summary>
    private IEnumerable<IrStatement> BindEvaluateNamed(EvaluateNamedStatementSyntax evaluate, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, evaluate.Span);
        if (!RequireFeature(LanguageFeature.NamingValues, scope.LanguageVersion, location) || evaluate.Naming.Target is MissingExpressionSyntax)
        {
            return [];
        }

        var targetLocation = new SourceLocation(scope.Source, evaluate.Naming.Target.Span);
        if (evaluate.Naming.Target is not InputExpressionSyntax { Name.Text: var name })
        {
            diagnostics.Report(DiagnosticDescriptors.ExpectedTarget, targetLocation);
            return [];
        }

        if (scope.HasName(name))
        {
            diagnostics.Report(DiagnosticDescriptors.NameAlreadyGiven, targetLocation, name, scope.Operation);
            return [];
        }

        if (BindNaming(evaluate.Naming, name, scope) is not { } naming)
        {
            return [];
        }

        if (scope.Names.TryGetValue(name, out var named))
        {
            named.IsUsed = true;
        }

        CheckEvaluated(naming.Value.Type, evaluate.Naming.Value, scope);
        return [naming, new IrEvaluate(new IrNamed(name, naming.Value.Type, targetLocation), location)];
    }

    /// <summary>
    /// G-IS-2: gives a value a name, from the next statement on (S-NEW-1). Null if that isn't valid, which is reported.
    /// </summary>
    private IrNaming? BindNaming(ChangeStatementSyntax statement, string name, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, statement.Span);
        var nameLocation = new SourceLocation(scope.Source, statement.Target.Span);
        var value = statement.Value is ValuesExpressionSyntax ? new IrErrorExpression(location) : BindExpression(statement.Value, scope);
        if (statement.Value is ValuesExpressionSyntax several)
        {
            diagnostics.Report(DiagnosticDescriptors.ValueCountMismatch, location, 1, several.Values.Length);
        }

        var owner = _byName.TryGetValue(name, out var symbol) ? (symbol is DataTypeSymbol ? "a type" : "an operation")
            : RedeType.TryGetBuiltIn(name, scope.LanguageVersion, out _) ? "a type"
            : RedeType.ReservedNames.Contains(name) ? "a later number type"
            : null;
        if (owner is not null)
        {
            diagnostics.Report(DiagnosticDescriptors.NameTakenByDeclaration, nameLocation, name, owner);
            return null;
        }

        // Even without a valid value, the name exists, so that using it isn't another mistake.
        scope.Names.Add(name, new NamedValue(name, value.Type, nameLocation) { IsUsed = scope.UnknownNames.Contains(name) });
        return new IrNaming(name, value, location);
    }

    /// <summary>
    /// G-IS-1: gives data of a context or record new values (S-DATA-2), or G-IS-2: names a value, if the target is a name that
    /// the operation doesn't have yet. Null if neither is valid, which is reported.
    /// </summary>
    private IrStatement? BindChange(ChangeStatementSyntax change, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, change.Span);
        if (!RequireFeature(LanguageFeature.ChangingData, scope.LanguageVersion, location))
        {
            return null;
        }

        if (change.Target is InputExpressionSyntax { Name.Text: var newName } && !scope.HasName(newName))
        {
            return BindNaming(change, newName, scope);
        }

        if (RootOf(change.Target) is { } name && !scope.HasName(name.Name.Text) && FindType(name.Name.Text, scope.LanguageVersion) is not null)
        {
            diagnostics.Report(DiagnosticDescriptors.ContextRequired, new SourceLocation(scope.Source, name.Span), name.Name.Text, "a type", "a value that the operation has");
            return null;
        }

        // Changing a number, text or record that the operation named doesn't use it. A context may have other names.
        var root = scope.Names.GetValueOrDefault(RootOf(change.Target)?.Name.Text ?? "");
        var wasUsed = root?.IsUsed;
        var targets = BindTargets(change.Target, scope);
        if (root is not null && !IsContext(root.Type))
        {
            root.IsUsed = wasUsed == true;
        }

        var values = change.Value is ValuesExpressionSyntax several ? several.Values : [change.Value];
        var isCountValid = targets.Count == values.Length && targets.Count > 1 == change.Value is ValuesExpressionSyntax;
        if (!isCountValid && change.Target is not MissingExpressionSyntax)
        {
            diagnostics.Report(DiagnosticDescriptors.ValueCountMismatch, location, targets.Count, values.Length);
        }

        // Every value is bound, so that its own mistakes are reported whatever is wrong with the target.
        var changes = ImmutableArray.CreateBuilder<IrDataChange>();
        for (var i = 0; i < values.Length; i++)
        {
            var target = isCountValid ? targets[i].Place : new IrErrorExpression(location);
            var value = BindExpression(values[i], scope with { Itself = targets.Count > 1 ? null : target });
            changes.Add(new IrDataChange(target, isCountValid ? Suit(value, target.Type, targets[i].Written) : value));
        }

        return isCountValid ? new IrChange(changes.ToImmutable(), location) : null;
    }

    /// <summary>The name that a target begins with.</summary>
    private static InputExpressionSyntax? RootOf(ExpressionSyntax target) => target switch
    {
        InputExpressionSyntax name => name,
        DetailExpressionSyntax detail => RootOf(detail.Value),
        DetailsExpressionSyntax details => RootOf(details.Value),
        _ => null,
    };

    /// <summary>
    /// The data that a target names, each as the expression that reads it, and as it is written. A context's own name stands
    /// for its primary value.
    /// </summary>
    private List<(IrExpression Place, string Written)> BindTargets(ExpressionSyntax target, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, target.Span);
        switch (target)
        {
            // A named number, text or record is itself what changes.
            case InputExpressionSyntax name when scope.Names.TryGetValue(name.Name.Text, out var named) && !IsContext(named.Type):
                return [(new IrNamed(named.Name, named.Type, location), named.Name)];

            case InputExpressionSyntax name:
                var input = BindInput(name, scope);
                if (input.Type.IsError)
                {
                    return [(input, name.Name.Text)];
                }

                if (PrimaryOf(input.Type) is { } primary)
                {
                    return [(new IrRead(input, primary.Name, primary.Type, location), name.Name.Text)];
                }

                diagnostics.Report(DiagnosticDescriptors.NoPrimaryValue, location, _typesById[input.Type.Name].Name,
                    $"it can't get a new one{ExampleOfData(input.Type, null, name)}");
                return [(new IrErrorExpression(location), name.Name.Text)];

            case DetailExpressionSyntax detail:
                return [(BindDetail(detail, location, scope), Written(detail))];

            case DetailsExpressionSyntax details:
                var value = BindExpression(details.Value, scope);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var places = new List<(IrExpression, string)>();
                foreach (var name in details.Names)
                {
                    var nameLocation = new SourceLocation(scope.Source, name.Span);
                    if (!name.IsMissing && !seen.Add(name.Text))
                    {
                        diagnostics.Report(DiagnosticDescriptors.DuplicateValueName, nameLocation, name.Text, Written(details));
                    }

                    places.Add((ReadData(value, name, nameLocation, scope), $"{Written(details.Value)}({name.Text})"));
                }

                return places;

            default:
                return [(new IrErrorExpression(location), "")];
        }

        static string Written(ExpressionSyntax expression) => expression switch
        {
            InputExpressionSyntax input => input.Name.Text,
            DetailExpressionSyntax detail => $"{Written(detail.Value)}({detail.Name.Text})",
            DetailsExpressionSyntax details => Written(details.Value),
            _ => "",
        };
    }

    /// <summary>
    /// The value as one of type <paramref name="needed"/>, reading its primary value if that is what suits (S-DATA-1). If
    /// neither does, that is reported, where <paramref name="target"/> is what the value is for.
    /// </summary>
    private IrExpression Suit(IrExpression value, RedeType needed, string target, bool isPrimary = false)
    {
        var read = ReadPrimary(value, needed);
        if (!RedeType.IsAssignable(read.Type, needed))
        {
            var hint = needed == RedeType.String && (IsNumber(value.Type) || IsBool(value.Type)) ? "; use 'to String' to convert it"
                : !needed.IsBuiltIn && PrimaryOf(needed) is { } primary && RedeType.IsAssignable(ReadPrimary(value, primary.Type).Type, primary.Type)
                    ? $"; use 'as {_typesById[needed.Name].Name}'"
                : "";
            diagnostics.Report(DiagnosticDescriptors.PrimaryValueMismatch, value.Location, Capitalize(Describe(value.Type)), target,
                $"{(isPrimary ? "whose primary value is" : "which is")} {Describe(needed)}", hint);
        }

        return read;
    }

    /// <summary>
    /// G-OP-4, G-VAL-10: the value must be a <c>Bool</c> (S-WHEN-1). A single comparison of numbers or text, perhaps with
    /// <c>not</c>, is an <see cref="IrCondition"/>, as it was before any other value could be a condition. Null if the
    /// condition isn't valid, which is reported.
    /// </summary>
    private IrQualification? BindCondition(WhenConditionSyntax condition, SourceLocation location, LogicScope scope)
    {
        if (!RequireFeature(LanguageFeature.Conditions, scope.LanguageVersion, location))
        {
            return null;
        }

        var not = condition.Value as NotExpressionSyntax;
        var tested = not?.Value ?? condition.Value;
        if (tested is ComparisonExpressionSyntax comparison)
        {
            return BindComparison(comparison, scope) switch
            {
                null => null,
                { Left.Type: var type } bound when type != RedeType.Bool => new IrCondition(not is not null, bound.Comparison, bound.Left, bound.Right, location),
                var bound => new IrHolds(not is null ? bound : new IrNot(bound, new SourceLocation(scope.Source, not.Span)), location),
            };
        }

        // Before 0.3.0, 'not' alone isn't the mistake in 'when not count'.
        var isLogic = tested is LogicExpressionSyntax || LanguageFeatures.IsAvailable(LanguageFeature.Logic, scope.LanguageVersion);
        var syntax = isLogic ? condition.Value : tested;
        return BindHolding(syntax, scope) is { } value ? new IrHolds(value, location) : null;
    }

    /// <summary>A value that must be a <c>Bool</c>, because something depends on whether it holds. Null if it isn't valid, which is reported.</summary>
    private IrExpression? BindHolding(ExpressionSyntax syntax, LogicScope scope)
    {
        var value = BindExpression(syntax, scope);
        if (value.Type.IsError)
        {
            return null;
        }

        if (!IsBool(value.Type))
        {
            diagnostics.Report(DiagnosticDescriptors.NotACondition, new SourceLocation(scope.Source, syntax.Span), Capitalize(Describe(value.Type)));
            return null;
        }

        return ReadPrimary(value, RedeType.Bool);
    }

    /// <summary>
    /// G-VAL-10: both sides must be numbers, or for <c>=</c> both text or both a <c>Bool</c>. Null if the comparison isn't
    /// valid, which is reported.
    /// </summary>
    private IrComparison? BindComparison(ComparisonExpressionSyntax comparison, LogicScope scope)
    {
        // The parser reports a third value.
        if (comparison.Comparison.IsMissing || comparison.Left is ComparisonExpressionSyntax)
        {
            return null;
        }

        var left = BindExpression(comparison.Left, scope);
        var right = BindExpression(comparison.Right, scope);
        var location = new SourceLocation(scope.Source, comparison.Span);
        var written = comparison.Comparison.Text;
        var kind = comparison.Comparison.Kind switch
        {
            TokenKind.LessThan => IrComparisonKind.Less,
            TokenKind.GreaterThan => IrComparisonKind.Greater,
            TokenKind.LessThanOrEqual => IrComparisonKind.LessOrEqual,
            TokenKind.GreaterThanOrEqual => IrComparisonKind.GreaterOrEqual,
            _ => IrComparisonKind.Equal,
        };

        var leftType = TypeOfSide(left.Type, comparison.Left, "its left side");
        var rightType = TypeOfSide(right.Type, comparison.Right, "its right side");
        if (leftType is null || rightType is null)
        {
            return null;
        }

        var problem = leftType != rightType ? (leftType == RedeType.Bool || rightType == RedeType.Bool ? "both must be a Bool" : "both must be numbers, or both text")
            : kind == IrComparisonKind.Equal || leftType == RedeType.Num ? null
            : $"{(leftType == RedeType.Bool ? "a Bool" : "text")} can only be compared with '='";
        if (problem is not null)
        {
            diagnostics.Report(DiagnosticDescriptors.ComparisonMismatch, location, written, Describe(left.Type), Describe(right.Type), problem);
            return null;
        }

        return new IrComparison(kind, ReadPrimary(left, leftType), ReadPrimary(right, leftType), location);

        RedeType? TypeOfSide(RedeType side, ExpressionSyntax syntax, string place)
        {
            if (IsNumber(side) || IsText(side) || IsBool(side))
            {
                return IsNumber(side) ? RedeType.Num : IsText(side) ? RedeType.String : RedeType.Bool;
            }

            ReportOperand(side, null, syntax, "it can't be compared", $"'{written}' compares numbers, text or Bools", place, scope);
            return null;
        }
    }

    /// <summary>G-VAL-10: both sides must be a <c>Bool</c>.</summary>
    private IrExpression BindLogic(LogicExpressionSyntax logic, SourceLocation location, LogicScope scope)
    {
        var written = logic.Operator.Text;
        var left = BindTested(logic.Left, $"'{written}' combines Bools", "its left side", "", scope);
        var hint = Unwrap(logic.Left) is ComparisonExpressionSyntax { Left: var compared, Comparison: { IsMissing: false } comparison }
            && !scope.Source.ToString(TextSpan.FromBounds(compared.Span.Start, logic.Right.Span.End)).Contains('\n')
            ? $"; compare it too, as in '{written} {scope.Source.ToString(compared.Span)} {comparison.Text} {scope.Source.ToString(logic.Right.Span)}'"
            : "";
        var right = BindTested(logic.Right, $"'{written}' combines Bools", "its right side", hint, scope);
        return left.Type.IsError || right.Type.IsError
            ? new IrErrorExpression(location)
            : new IrLogic(logic.Operator.Kind == TokenKind.BarBar, left, right, location);

        // The comparison closest to the operator.
        static ExpressionSyntax Unwrap(ExpressionSyntax syntax) => syntax switch
        {
            LogicExpressionSyntax inner => Unwrap(inner.Right),
            NotExpressionSyntax not => not.Value,
            _ => syntax,
        };
    }

    /// <summary>A value that must be a <c>Bool</c>, or stand for one. An error if it isn't, which is reported.</summary>
    private IrExpression BindTested(ExpressionSyntax syntax, string requirement, string place, string hint, LogicScope scope)
    {
        var value = BindExpression(syntax, scope);
        if (value.Type.IsError || IsBool(value.Type))
        {
            return ReadPrimary(value, RedeType.Bool);
        }

        ReportOperand(value.Type, RedeType.Bool, syntax, "it can't be true or false", requirement, place, scope, hint);
        return new IrErrorExpression(value.Location);
    }

    /// <summary>G-EVAL-1: only contexts can be evaluated, one or several together (G-VAL-3).</summary>
    private IrEvaluate BindEvaluate(EvaluateStatementSyntax evaluate, LogicScope scope)
    {
        var target = evaluate.Target is OperableExpressionSyntax operable
            ? BindOperable(operable, scope)
            : BindEvaluated(evaluate.Target, scope);
        return new IrEvaluate(target, new SourceLocation(scope.Source, evaluate.Span));
    }

    /// <summary>G-VAL-3: every value between the brackets must be a context; one context alone is just that context.</summary>
    private IrExpression BindOperable(OperableExpressionSyntax operable, LogicScope scope)
    {
        var contexts = operable.Contexts.Select(c => BindEvaluated(c, scope)).ToImmutableArray();
        return contexts is [var only] ? only : new IrOperable(contexts, new SourceLocation(scope.Source, operable.Span));
    }

    private IrExpression BindEvaluated(ExpressionSyntax expression, LogicScope scope)
    {
        var value = BindExpression(expression, scope);
        CheckEvaluated(value.Type, expression, scope);
        return value;
    }

    private void CheckEvaluated(RedeType type, ExpressionSyntax expression, LogicScope scope)
    {
        if (!type.IsError && !IsContext(type))
        {
            var hint = !type.IsBuiltIn ? ""
                : expression is BinaryExpressionSyntax { Right: AsExpressionSyntax } ? "; 'as' applies first, so put what comes before it in parentheses"
                : "; use 'as' to treat a value as a context";
            diagnostics.Report(
                DiagnosticDescriptors.EvaluateRequiresContext, new SourceLocation(scope.Source, expression.Span), Describe(type), hint);
        }
    }

    private IrExpression BindExpression(ExpressionSyntax expression, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, expression.Span);
        switch (expression)
        {
            // An unterminated string was already reported (RL0002) and swallowed the rest of its line;
            // treat it as an error so it causes no further diagnostics.
            case StringLiteralSyntax { IsTerminated: false }:
                return new IrErrorExpression(location);

            case StringLiteralSyntax literal:
                return new IrLiteral(RedeType.String, literal.Value, location);

            case TextExpressionSyntax text:
                return BindText(text, location, scope);

            case NumberLiteralSyntax number:
                return BindNumber(number, isNegative: false, location, scope);

            case BoolLiteralSyntax boolean:
                return new IrLiteral(RedeType.Bool, boolean.Value, location);

            case NegativeExpressionSyntax { Value: NumberLiteralSyntax number }:
                return BindNumber(number, isNegative: true, location, scope);

            case NegativeExpressionSyntax negative:
                return BindNegative(negative, location, scope);

            case BinaryExpressionSyntax binary:
                return BindBinary(binary, location, scope);

            case ComparisonExpressionSyntax or NotExpressionSyntax or LogicExpressionSyntax
                when !RequireFeature(LanguageFeature.Logic, scope.LanguageVersion, location):
                return new IrErrorExpression(location);

            case ComparisonExpressionSyntax comparison:
                return BindComparison(comparison, scope) ?? (IrExpression)new IrErrorExpression(location);

            case NotExpressionSyntax not:
                var reversed = BindTested(not.Value, "'not' reverses a Bool", "the value after it", "", scope);
                return reversed.Type.IsError ? new IrErrorExpression(location) : new IrNot(reversed, location);

            case LogicExpressionSyntax logic:
                return BindLogic(logic, location, scope);

            case ParenthesizedExpressionSyntax group:
                return RequireFeature(LanguageFeature.Grouping, scope.LanguageVersion, location)
                    ? BindExpression(group.Value, scope)
                    : new IrErrorExpression(location);

            case InputExpressionSyntax input:
                return BindInput(input, scope);

            case InstanceExpressionSyntax instance:
                return BindInstance(instance, location, scope);

            case ItselfExpressionSyntax:
                if (scope.Itself is null && RequireFeature(LanguageFeature.ChangingData, scope.LanguageVersion, location))
                {
                    diagnostics.Report(DiagnosticDescriptors.MisplacedItself, location);
                }

                return scope.Itself is null ? new IrErrorExpression(location) : scope.Itself with { Location = location };

            case ThisExpressionSyntax:
                if (scope.This is { } type)
                {
                    return new IrThis(type.Type, location);
                }

                diagnostics.Report(DiagnosticDescriptors.MisplacedThis, location);
                return new IrErrorExpression(location);

            case QualifierUseSyntax use:
                return BindQualifierUse(use, location, scope);

            case UnknownQualifierSyntax unknown:
                ReportUnknownQualifier(BindExpression(unknown.Value, scope).Type, unknown.Words, scope);
                return new IrErrorExpression(location);

            case AmbiguousExpressionSyntax ambiguous:
                return Choose(ambiguous, scope) is { } chosen ? BindExpression(chosen, scope) : new IrErrorExpression(location);

            case DetailExpressionSyntax detail:
                return BindDetail(detail, location, scope);

            case AsExpressionSyntax asExpression:
                return BindAs(asExpression, scope);

            case ToExpressionSyntax to:
                return BindTo(to, location, scope);

            default:
                return new IrErrorExpression(location);
        }
    }

    private IrExpression BindNumber(NumberLiteralSyntax number, bool isNegative, SourceLocation location, LogicScope scope) =>
        RequireFeature(LanguageFeature.NumberValues, scope.LanguageVersion, location)
            ? new IrLiteral(RedeType.Num, Number(number.Literal, isNegative), location)
            : new IrErrorExpression(location);

    /// <summary>
    /// G-LEX-5: a string with values in it. Each part of the result is text: numbers and Bools are converted, and contexts and records
    /// are read (S-TEXT-1).
    /// </summary>
    private IrExpression BindText(TextExpressionSyntax text, SourceLocation location, LogicScope scope)
    {
        if (!text.IsTerminated || !RequireFeature(LanguageFeature.TextWithValues, scope.LanguageVersion, location))
        {
            return new IrErrorExpression(location);
        }

        var parts = ImmutableArray.CreateBuilder<IrExpression>();
        for (var i = 0; i < text.Pieces.Length; i++)
        {
            var piece = text.Pieces[i];
            if (piece.Value is string { Length: > 0 } characters)
            {
                parts.Add(new IrLiteral(RedeType.String, characters, new SourceLocation(scope.Source, piece.Span)));
            }

            if (i < text.Values.Length)
            {
                parts.Add(BindTextValue(text.Values[i], scope));
            }
        }

        return parts.Any(p => p.Type.IsError) ? new IrErrorExpression(location) : new IrText(parts.ToImmutable(), location);
    }

    private IrExpression BindTextValue(ExpressionSyntax syntax, LogicScope scope)
    {
        var value = BindExpression(syntax, scope);
        if (value.Type.IsError || IsText(value.Type))
        {
            return ReadPrimary(value, RedeType.String);
        }

        if (IsNumber(value.Type) || IsBool(value.Type))
        {
            return new IrConvert(ReadPrimary(value, IsNumber(value.Type) ? RedeType.Num : RedeType.Bool), RedeType.String, value.Location);
        }

        ReportOperand(value.Type, null, syntax, "it can't be put in a string", "Only text, numbers and Bools can be put in a string", "this", scope);
        return new IrErrorExpression(value.Location);
    }

    /// <summary>G-VAL-7: <c>-value</c> has the type of the value (S-NUM-3).</summary>
    private IrExpression BindNegative(NegativeExpressionSyntax negative, SourceLocation location, LogicScope scope)
    {
        if (!RequireFeature(LanguageFeature.Arithmetic, scope.LanguageVersion, location))
        {
            return new IrErrorExpression(location);
        }

        var value = BindExpression(negative.Value, scope);
        if (IsNumber(value.Type))
        {
            return new IrNegative(value, location);
        }

        ReportOperand(value.Type, RedeType.Num, negative.Value, "'-' can't be used with it", "'-' works with numbers", "the value after it", scope);
        return new IrErrorExpression(location);
    }

    /// <summary>
    /// G-VAL-7: both sides must be numbers, or for <c>+</c> both text, where a context or record stands for its primary
    /// value. The result has the type of the left side (S-NUM-3), so only the right side is read.
    /// </summary>
    private IrExpression BindBinary(BinaryExpressionSyntax binary, SourceLocation location, LogicScope scope)
    {
        if (!RequireFeature(LanguageFeature.Arithmetic, scope.LanguageVersion, location))
        {
            return new IrErrorExpression(location);
        }

        var left = BindExpression(binary.Left, scope);
        var right = BindExpression(binary.Right, scope);
        var written = binary.Operator.Text;
        var isPlus = binary.Operator.Kind == TokenKind.Plus;
        if (isPlus && IsText(left.Type) && IsText(right.Type))
        {
            return new IrOperator(IrOperatorKind.Join, left, ReadPrimary(right, RedeType.String), location);
        }

        if (isPlus && (IsText(left.Type) && IsNumber(right.Type) || IsNumber(left.Type) && IsText(right.Type)))
        {
            var (side, syntax, type) = IsNumber(left.Type) ? ("left", binary.Left, left.Type) : ("right", binary.Right, right.Type);
            diagnostics.Report(DiagnosticDescriptors.OperandMismatch, new SourceLocation(scope.Source, syntax.Span),
                "'+' joins text with text", $"its {side} side", $"{DescribeWithPrimary(type)}; use 'to String' to convert it");
            return new IrErrorExpression(location);
        }

        var isValid = CheckSide(left.Type, right.Type, binary.Left, "left");
        isValid &= CheckSide(right.Type, left.Type, binary.Right, "right");
        if (!isValid)
        {
            return new IrErrorExpression(location);
        }

        var kind = binary.Operator.Kind switch
        {
            TokenKind.Plus => IrOperatorKind.Add,
            TokenKind.Minus => IrOperatorKind.Subtract,
            TokenKind.Asterisk => IrOperatorKind.Multiply,
            TokenKind.Slash => IrOperatorKind.Divide,
            _ => IrOperatorKind.Remainder,
        };
        if (kind is IrOperatorKind.Divide or IrOperatorKind.Remainder && right is IrLiteral { Value: RedeNumber { IsZero: true } })
        {
            diagnostics.Report(DiagnosticDescriptors.DivisionByZero, location);
        }

        return new IrOperator(kind, left, ReadPrimary(right, RedeType.Num), location);

        bool CheckSide(RedeType type, RedeType other, ExpressionSyntax syntax, string side)
        {
            if (IsNumber(type))
            {
                return true;
            }

            // Text next to '+' is fine by itself, so only the other side is a mistake.
            if (!type.IsError && !(isPlus && IsText(type)))
            {
                ReportOperand(type, isPlus && IsText(other) ? RedeType.String : RedeType.Num, syntax, $"'{written}' can't be used with it",
                    isPlus ? "'+' works with numbers and text" : $"'{written}' works with numbers", $"its {side} side", scope);
            }

            return false;
        }
    }

    /// <summary>Whether a value of this type is a number, or stands for one (S-DATA-1).</summary>
    private bool IsNumber(RedeType type) => type == RedeType.Num || PrimaryOf(type)?.Type == RedeType.Num;

    /// <summary>Whether it is a <c>Bool</c>, or a context or record whose primary value is one.</summary>
    private bool IsBool(RedeType type) => type == RedeType.Bool || PrimaryOf(type)?.Type == RedeType.Bool;

    /// <summary>Whether a value of this type is text, or stands for it (S-DATA-1).</summary>
    private bool IsText(RedeType type) => type == RedeType.String || PrimaryOf(type)?.Type == RedeType.String;

    /// <summary>
    /// Reports a value of a type that isn't, and doesn't stand for, one that is needed. <paramref name="consequence"/> says what can't
    /// be done with a type that has no primary value, and <paramref name="requirement"/> what is needed. The message suggests data of type
    /// <paramref name="wanted"/>, or of any built-in type if null.
    /// </summary>
    private void ReportOperand(
        RedeType type, RedeType? wanted, ExpressionSyntax syntax, string consequence, string requirement, string place, LogicScope scope, string hint = "")
    {
        var primary = PrimaryOf(type);
        if (type.IsError || primary?.Type.IsError == true)
        {
            return;
        }

        var location = new SourceLocation(scope.Source, syntax.Span);
        if (!type.IsBuiltIn && primary is null)
        {
            diagnostics.Report(DiagnosticDescriptors.NoPrimaryValue, location, _typesById[type.Name].Name, consequence + ExampleOfData(type, wanted, syntax));
            return;
        }

        diagnostics.Report(DiagnosticDescriptors.OperandMismatch, location, requirement, place, DescribeWithPrimary(type) + hint);
    }

    /// <summary>A hint that names data of type <paramref name="wanted"/>, or of any built-in type if null.</summary>
    private string ExampleOfData(RedeType type, RedeType? wanted, ExpressionSyntax syntax) =>
        FieldsOf(type).FirstOrDefault(f => wanted is null ? f.Type.IsBuiltIn : f.Type == wanted) is { } field && syntax is InputExpressionSyntax input
            ? $"; name one of its data instead, such as '{input.Name.Text}({field.Name})'"
            : "";

    private string DescribeWithPrimary(RedeType type) =>
        Describe(type) + (PrimaryOf(type) is { } primary ? $", whose primary value is {Describe(primary.Type)}" : "");

    /// <summary>
    /// G-VAL-4: a name is one of the operation's own (an input context, or a value it has named), or else a type, which makes
    /// a new instance (G-VAL-5).
    /// </summary>
    private IrExpression BindInput(InputExpressionSyntax input, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, input.Span);
        if (scope.Parameters.FirstOrDefault(p => p.Name == input.Name.Text) is { } parameter)
        {
            return new IrInput(parameter.Name, parameter.Type, location);
        }

        if (scope.Names.TryGetValue(input.Name.Text, out var named))
        {
            named.IsUsed = true;
            return new IrNamed(named.Name, named.Type, location);
        }

        if (FindType(input.Name.Text, scope.LanguageVersion) is { } type)
        {
            return BindNew(type, [], location, scope);
        }

        // Before 0.2.0, 'score to Text' and 'order is Order' are names.
        foreach (var word in input.Name.Words.Skip(1))
        {
            LanguageFeature? feature = word.Text switch
            {
                "to" => LanguageFeature.Converting,
                "is" => LanguageFeature.NamingValues,
                _ => null,
            };
            if (feature is { } needed && !RequireFeature(needed, scope.LanguageVersion, location))
            {
                return new IrErrorExpression(location);
            }
        }

        // Before 0.3.0, 'True' is a name.
        if (input.Name.Text is "True" or "False" && !RequireFeature(LanguageFeature.BoolValues, scope.LanguageVersion, location))
        {
            return new IrErrorExpression(location);
        }

        if (MisspelledQualifier(input, scope) is var (asked, words))
        {
            ReportUnknownQualifier(asked, words, scope);
            return new IrErrorExpression(location);
        }

        scope.UnknownNames.Add(input.Name.Text);
        if (!scope.HasUnknownInputs)
        {
            diagnostics.Report(DiagnosticDescriptors.UnknownInput, location, input.Name.Text, scope.KnownNames, HintFor(input.Name.Text, scope));
        }

        return new IrErrorExpression(location);
    }

    /// <summary>
    /// Words that aren't a name, but begin with one and go on almost like a qualifier that it has: the type of that value, and
    /// the other words.
    /// </summary>
    private (RedeType Asked, ImmutableArray<Token> Words)? MisspelledQualifier(InputExpressionSyntax input, LogicScope scope)
    {
        var words = input.Name.Words;
        for (var length = words.Length - 1; length > 0; length--)
        {
            var name = string.Join(' ', words.Take(length).Select(w => w.Text));
            if ((scope.Parameters.FirstOrDefault(p => p.Name == name)?.Type ?? scope.Names.GetValueOrDefault(name)?.Type) is { IsError: false } type
                && Spelling.Hint(string.Join(' ', words.Skip(length).Select(w => w.Text)), PhrasesOf(type)) != ".")
            {
                return (type, words[length..]);
            }
        }

        return null;
    }

    /// <summary>
    /// The end of a message about an unknown name. It may be a <c>Bool</c> as other languages write it, or data of <c>this</c>.
    /// </summary>
    private string HintFor(string name, LogicScope scope) =>
        scope.This is { } type && FieldsOf(type.Type).Any(f => f.Name == name) ? $"; did you mean 'this({name})'?"
        : name is "true" or "false" && LanguageFeatures.IsAvailable(LanguageFeature.BoolValues, scope.LanguageVersion)
            ? $"; did you mean '{Capitalize(name)}'?"
            : ".";

    /// <summary>The declared or built-in type with this name, if there is one. What an older capability declares comes first.</summary>
    private RedeType? FindType(string name, LanguageVersion version) =>
        _byName.TryGetValue(name, out var symbol) && symbol is DataTypeSymbol type ? type.Type
        : RedeType.TryGetBuiltIn(name, version, out var builtIn) ? builtIn
        : null;

    /// <summary>G-VAL-5: a new instance with the given data. An operation's own name is never a type here.</summary>
    private IrExpression BindInstance(InstanceExpressionSyntax instance, SourceLocation location, LogicScope scope)
    {
        var name = instance.Name.Name.Text;
        var type = scope.HasName(name) ? null : FindType(name, scope.LanguageVersion);
        if (type is not null)
        {
            return BindNew(type, instance.Values, location, scope);
        }

        if (RequireFeature(LanguageFeature.NewInstances, scope.LanguageVersion, location))
        {
            var nameLocation = new SourceLocation(scope.Source, instance.Name.Span);
            if (scope.HasName(name) || _byName.ContainsKey(name))
            {
                diagnostics.Report(DiagnosticDescriptors.ContextRequired, nameLocation, name, scope.HasName(name) ? "a value" : "an operation", "a type");
            }
            else
            {
                diagnostics.Report(DiagnosticDescriptors.UnknownInput, nameLocation, name, scope.KnownNames, ".");
            }
        }

        return new IrErrorExpression(location);
    }

    private IrExpression BindNew(RedeType type, ImmutableArray<ExpressionSyntax> given, SourceLocation location, LogicScope scope)
    {
        if (!RequireFeature(LanguageFeature.NewInstances, scope.LanguageVersion, location))
        {
            return new IrErrorExpression(location);
        }

        if (type.IsBuiltIn)
        {
            if (!given.IsEmpty)
            {
                diagnostics.Report(DiagnosticDescriptors.NoPrimaryValue, location, type.Name, "it takes nothing in '[ ]'; write the value by itself");
            }

            return new IrLiteral(type, type.BuiltInDefault!, location);
        }

        var symbol = _typesById[type.Name];
        if (!scope.DependsOn.Contains(symbol.Id))
        {
            scope.DependsOn.Add(symbol.Id);
        }

        var fields = FieldsOf(type);
        var data = ImmutableArray.CreateBuilder<IrGivenData>();
        for (var i = 0; i < given.Length; i++)
        {
            if (BindGiven(given[i], i, fields, symbol, scope) is not { } bound)
            {
                continue;
            }

            if (data.Any(d => d.Name == bound.Name))
            {
                diagnostics.Report(DiagnosticDescriptors.DuplicateData, new SourceLocation(scope.Source, given[i].Span), bound.Name);
                continue;
            }

            data.Add(bound);
        }

        return new IrInstance(type, data.ToImmutable(), location);
    }

    /// <summary>
    /// One of the values in an instance's brackets: <c>name[value]</c> if the type has data with that name, and otherwise the
    /// primary value, which has to be the first. Null if it is neither, which is reported.
    /// </summary>
    private IrGivenData? BindGiven(ExpressionSyntax given, int index, ImmutableArray<IrField> fields, DataTypeSymbol symbol, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, given.Span);
        if (given is InstanceExpressionSyntax { Name.Name: var name } instance)
        {
            if (fields.FirstOrDefault(f => !f.IsPrimary && f.Name == name.Text) is { } field)
            {
                if (instance.Values is not [var only])
                {
                    if (!instance.CloseBracket.IsMissing)
                    {
                        diagnostics.Report(DiagnosticDescriptors.ValueCountMismatch, location, 1, instance.Values.Length);
                    }

                    return null;
                }

                return new IrGivenData(field.Name, Suit(BindExpression(only, scope), field.Type, field.Name));
            }

            if (!scope.HasName(name.Text) && !_byName.ContainsKey(name.Text) && FindType(name.Text, scope.LanguageVersion) is null)
            {
                ReportUnknownData(name, symbol.Type, scope, "without a name");
                return null;
            }
        }

        var value = BindExpression(given, scope);
        if (index > 0)
        {
            diagnostics.Report(DiagnosticDescriptors.MisplacedPrimaryValue, location);
            return null;
        }

        if (fields.FirstOrDefault(f => f.IsPrimary) is not { } primary)
        {
            diagnostics.Report(DiagnosticDescriptors.NoPrimaryValue, location, symbol.Name, fields.IsEmpty
                ? "it takes nothing in '[ ]'"
                : $"its data must be named, as in '{symbol.Name} [{fields[0].Name}[…]]'");
            return null;
        }

        return new IrGivenData(primary.Name, Suit(value, primary.Type, symbol.Name, isPrimary: true));
    }

    /// <summary>G-VAL-6: <c>value(name)</c> is the data called <c>name</c>, never the primary value.</summary>
    private IrExpression BindDetail(DetailExpressionSyntax detail, SourceLocation location, LogicScope scope)
    {
        if (!RequireFeature(LanguageFeature.ReadingData, scope.LanguageVersion, location))
        {
            return new IrErrorExpression(location);
        }

        return ReadData(BindExpression(detail.Value, scope), detail.Name, location, scope);
    }

    private IrExpression ReadData(IrExpression value, NameSyntax name, SourceLocation location, LogicScope scope)
    {
        if (value.Type.IsError || name.IsMissing)
        {
            return new IrErrorExpression(location);
        }

        if (FieldsOf(value.Type).FirstOrDefault(f => !f.IsPrimary && f.Name == name.Text) is { } field)
        {
            return new IrRead(value, field.Name, field.Type, location);
        }

        ReportUnknownData(name, value.Type, scope);
        return new IrErrorExpression(location);
    }

    private void ReportUnknownData(NameSyntax name, RedeType type, LogicScope scope, string primaryUse = "without parentheses")
    {
        var fields = FieldsOf(type);
        var names = fields.Where(f => !f.IsPrimary).Select(f => $"'{f.Name}'").ToList();
        var has = names.Count > 0 ? $"it has {string.Join(", ", names)}"
            : fields.IsEmpty ? "it has none"
            : $"it has only a primary value, which is used {primaryUse}";
        diagnostics.Report(
            DiagnosticDescriptors.UnknownData, new SourceLocation(scope.Source, name.Span), Capitalize(Describe(type)), name.Text, has);
    }

    /// <summary>The data of a context or record; none for a built-in type.</summary>
    private ImmutableArray<IrField> FieldsOf(RedeType type) =>
        _typesById.TryGetValue(type.Name, out var symbol) ? _boundTypes[symbol].Fields : [];

    private IrField? PrimaryOf(RedeType type) => FieldsOf(type).FirstOrDefault(f => f.IsPrimary);

    /// <summary>
    /// S-DATA-1: where <paramref name="needed"/> is needed, a context or record whose primary value is one gives that.
    /// Anything else is returned as it is, for the caller to check.
    /// </summary>
    private IrExpression ReadPrimary(IrExpression value, RedeType needed) =>
        !RedeType.IsAssignable(value.Type, needed) && PrimaryOf(value.Type) is { } primary && RedeType.IsAssignable(primary.Type, needed)
            ? new IrRead(value, primary.Name, primary.Type, value.Location)
            : value;

    /// <summary>The context or record that a value becomes, which the operation then depends on. Null if there is none, which is reported.</summary>
    private DataTypeSymbol? BindTargetType(NameSyntax name, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, name.Span);
        if (!_byName.TryGetValue(name.Text, out var symbol))
        {
            diagnostics.Report(DiagnosticDescriptors.UnknownName, location, "context or record", name.Text,
                Spelling.Hint(name.Text, _byName.Values.OfType<DataTypeSymbol>().Select(t => t.Name)));
            return null;
        }

        if (symbol is not DataTypeSymbol target)
        {
            diagnostics.Report(DiagnosticDescriptors.ContextRequired, location, name.Text, "an operation", "a context or record");
            return null;
        }

        if (!scope.DependsOn.Contains(target.Id))
        {
            scope.DependsOn.Add(target.Id);
        }

        return target;
    }

    /// <summary>
    /// G-VAL-8: <c>value to Type</c> turns a number or a Bool into text, which is then the primary value of a new <c>Type</c> unless
    /// that is <c>String</c> itself.
    /// </summary>
    private IrExpression BindTo(ToExpressionSyntax expression, SourceLocation location, LogicScope scope)
    {
        if (!RequireFeature(LanguageFeature.Converting, scope.LanguageVersion, location))
        {
            return new IrErrorExpression(location);
        }

        var value = BindExpression(expression.Value, scope);
        if (expression.Target.IsMissing)
        {
            return new IrErrorExpression(location);
        }

        var targetName = expression.Target.Text;
        DataTypeSymbol? target = null;
        var needed = FindType(targetName, scope.LanguageVersion);
        if (needed is null || !needed.IsBuiltIn)
        {
            target = BindTargetType(expression.Target, scope);
            if (target is null || value.Type.IsError)
            {
                return new IrErrorExpression(location);
            }

            if (PrimaryOf(target.Type) is not { } primary)
            {
                diagnostics.Report(
                    DiagnosticDescriptors.NoPrimaryValue, new SourceLocation(scope.Source, expression.Target.Span), targetName, "nothing can be converted to it");
                return new IrErrorExpression(location);
            }

            needed = primary.Type;
        }

        if (value.Type.IsError || needed.IsError)
        {
            return new IrErrorExpression(location);
        }

        if (RedeType.IsAssignable(ReadPrimary(value, needed).Type, needed))
        {
            diagnostics.Report(DiagnosticDescriptors.NothingToConvert, location, Capitalize(Describe(value.Type)), targetName,
                target is null ? $"leave out 'to {targetName}'" : $"use 'as {targetName}'");
            return new IrErrorExpression(location);
        }

        if (needed != RedeType.String || !(IsNumber(value.Type) || IsBool(value.Type)))
        {
            diagnostics.Report(DiagnosticDescriptors.NoConversion, location, Capitalize(Describe(value.Type)), targetName);
            return new IrErrorExpression(location);
        }

        var text = new IrConvert(ReadPrimary(value, IsNumber(value.Type) ? RedeType.Num : RedeType.Bool), needed, location);
        return target is null ? text : new IrAs(text, target.Id, location);
    }

    /// <summary>
    /// G-VAL-2: <c>value as Type</c> needs a declared context or record with a primary value that the value suits.
    /// </summary>
    private IrExpression BindAs(AsExpressionSyntax expression, LogicScope scope)
    {
        var location = new SourceLocation(scope.Source, expression.Span);
        var value = BindExpression(expression.Value, scope);
        if (expression.Target.IsMissing)
        {
            return new IrErrorExpression(location);
        }

        if (BindTargetType(expression.Target, scope) is not { } target)
        {
            return new IrErrorExpression(location);
        }

        var targetName = target.Name;
        var targetLocation = new SourceLocation(scope.Source, expression.Target.Span);
        if (target.IsRecord && !RequireFeature(LanguageFeature.AsRecord, scope.LanguageVersion, targetLocation))
        {
            return new IrErrorExpression(location);
        }

        if (!value.Type.IsError)
        {
            var primary = PrimaryOf(target.Type);
            if (primary is null)
            {
                diagnostics.Report(DiagnosticDescriptors.NoPrimaryValue, targetLocation, targetName, $"{Describe(value.Type)} can't be used as it");
            }
            else if (ReadPrimary(value, primary.Type) is IrRead read && !ReferenceEquals(read, value))
            {
                value = RequireFeature(LanguageFeature.ReadingData, scope.LanguageVersion, location) ? read : new IrErrorExpression(location);
            }
            else if (!RedeType.IsAssignable(value.Type, primary.Type))
            {
                diagnostics.Report(DiagnosticDescriptors.PrimaryValueMismatch, location, Capitalize(Describe(value.Type)), targetName, $"whose primary value is {Describe(primary.Type)}",
                    primary.Type == RedeType.String && (IsNumber(value.Type) || IsBool(value.Type))
                        && LanguageFeatures.IsAvailable(LanguageFeature.Converting, scope.LanguageVersion) ? $"; use 'to {targetName}' to convert it" : "");
            }
        }

        return new IrAs(value, target.Id, location);
    }

    private static string Capitalize(string phrase) => char.ToUpperInvariant(phrase[0]) + phrase[1..];

    private bool IsContext(RedeType type) =>
        _typesById.TryGetValue(type.Name, out var symbol) && !symbol.IsRecord;

    /// <summary>A type as a phrase for messages: "a Num", "a String", "the record 'Point'", "the context 'Position'".</summary>
    private string Describe(RedeType type)
    {
        if (type.IsBuiltIn)
        {
            return ("AEIOU".Contains(type.Name[0]) ? "an " : "a ") + type.Name;
        }

        return _typesById.TryGetValue(type.Name, out var symbol)
            ? $"the {(symbol.IsRecord ? "record" : "context")} '{symbol.Name}'"
            : type.Name;
    }

    /// <summary>The description as readable text: tokens joined, with a single space wherever trivia separated them.</summary>
    private static string NormalizeDescription(ImmutableArray<Token> description)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < description.Length; i++)
        {
            if (i > 0 && (!description[i].LeadingTrivia.IsEmpty || !description[i - 1].TrailingTrivia.IsEmpty))
            {
                builder.Append(' ');
            }

            builder.Append(description[i].Text);
        }

        return builder.ToString();
    }

    private static string DisplayName(RedeType type)
    {
        var colon = type.Name.LastIndexOf(':'); // a capability id may contain ':', a name can't
        return colon >= 0 ? type.Name[(colon + 1)..] : type.Name;
    }

    // ---- Pass 3: records may not contain themselves ----

    private void CheckRecordCycles(Dictionary<DataTypeSymbol, List<DataTypeSymbol>> uses)
    {
        foreach (var (record, path) in Cycles.Find(uses))
        {
            var chain = string.Join(" → ", path.Prepend(record).Select(r => r.Name));
            diagnostics.Report(DiagnosticDescriptors.RecursiveRecord, record.NameLocation, record.Name, chain);
        }
    }
}

/// <summary>
/// G-DATA-2: finds type names in a description. A type name matches a run of consecutive description words
/// (separated only by whitespace or comments, never by punctuation) that equals the name's words exactly,
/// case-sensitively. Scanning left to right, the longest name starting at each word wins; matched words are
/// consumed. Every match is a type; all other text is ignored.
/// </summary>
internal sealed class TypeNameMatcher
{
    private readonly Dictionary<string, List<(string[] Words, object Target)>> _byFirstWord = new(StringComparer.Ordinal);

    public TypeNameMatcher(IEnumerable<DataTypeSymbol> symbols)
    {
        foreach (var symbol in symbols)
        {
            Add(symbol.Name, symbol);
        }

        // A declared name comes first: a capability written for an older version can still have one that the language has
        // taken since. G-NAME-2: the reserved names aren't types, but a description that names one should say so.
        foreach (var (name, target) in RedeType.BuiltIns.Select(t => (t.Name, (object)t)).Concat(RedeType.ReservedNames.Select(n => (n, (object)n))))
        {
            if (!_byFirstWord.TryGetValue(name, out var list) || !list.Exists(c => c.Words.Length == 1))
            {
                Add(name, target);
            }
        }

        foreach (var candidates in _byFirstWord.Values)
        {
            candidates.Sort((a, b) => b.Words.Length.CompareTo(a.Words.Length));
        }
    }

    private void Add(string name, object target)
    {
        var words = name.Split(' ');
        if (!_byFirstWord.TryGetValue(words[0], out var list))
        {
            _byFirstWord[words[0]] = list = [];
        }

        list.Add((words, target));
    }

    public IEnumerable<(object Target, TextSpan Span)> FindTypeNames(ImmutableArray<Token> description)
    {
        var i = 0;
        while (i < description.Length)
        {
            var match = description[i].Kind == TokenKind.DescriptionWord ? LongestMatchAt(description, i) : null;
            if (match is { } found)
            {
                yield return (found.Target, TextSpan.FromBounds(description[i].Span.Start, description[i + found.Length - 1].Span.End));
                i += found.Length;
            }
            else
            {
                i++;
            }
        }
    }

    private (object Target, int Length)? LongestMatchAt(ImmutableArray<Token> description, int start)
    {
        if (!_byFirstWord.TryGetValue(description[start].Text, out var candidates))
        {
            return null;
        }

        foreach (var (words, target) in candidates)
        {
            if (start + words.Length > description.Length)
            {
                continue;
            }

            var matches = true;
            for (var w = 0; w < words.Length && matches; w++)
            {
                var token = description[start + w];
                matches = token.Kind == TokenKind.DescriptionWord && token.Text == words[w];
            }

            if (matches)
            {
                return (target, words.Length);
            }
        }

        return null;
    }
}
