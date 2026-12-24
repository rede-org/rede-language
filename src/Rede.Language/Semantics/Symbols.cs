using System.Diagnostics.CodeAnalysis;
using Rede.Language.Ir;

namespace Rede.Language.Semantics;

/// <summary>
/// A named entity source code can refer to: a context type, an operation, a behavior, a composition,
/// or a capability alias. Symbol identity (<see cref="Id"/>) is preserved into the IR.
/// PROVISIONAL: concrete symbol kinds are added as the grammar defines the constructs.
/// </summary>
public abstract class Symbol(string name, IrOrigin origin)
{
    public string Name { get; } = name;

    /// <summary>Where the symbol was declared: the application or a capability package.</summary>
    public IrOrigin Origin { get; } = origin;

    public IrSymbolId Id => new(Origin, Name);

    public override string ToString() => Id.ToString();
}

/// <summary>A declared symbol: anything with a <c>Name :: …</c> declaration. All share one set of names (G-NAME-1).</summary>
public abstract class DeclaredSymbol(string name, IrOrigin origin, Syntax.DeclarationSyntax syntax, Text.SourceText source)
    : Symbol(name, origin)
{
    public Syntax.DeclarationSyntax DeclarationSyntax { get; } = syntax;
    public Text.SourceText Source { get; } = source;
    public Text.SourceLocation NameLocation => new(Source, DeclarationSyntax.NameSpan);
}

/// <summary>A declared context or record type (G-DATA-1).</summary>
public sealed class DataTypeSymbol(string name, IrOrigin origin, Syntax.DataTypeDeclarationSyntax syntax, Text.SourceText source)
    : DeclaredSymbol(name, origin, syntax, source)
{
    public Syntax.DataTypeDeclarationSyntax Syntax { get; } = syntax;
    public bool IsRecord => Syntax.IsRecord;
    public RedeType Type => RedeType.Named(Id.ToString());
}

/// <summary>A declared operation (G-OP-1).</summary>
public sealed class OperationSymbol(string name, IrOrigin origin, Syntax.OperationDeclarationSyntax syntax, Text.SourceText source)
    : DeclaredSymbol(name, origin, syntax, source)
{
    public Syntax.OperationDeclarationSyntax Syntax { get; } = syntax;
}

/// <summary>A lexical scope. Lookups fall back to the parent scope.</summary>
public sealed class Scope(Scope? parent)
{
    private readonly Dictionary<string, Symbol> _symbols = new(StringComparer.Ordinal);

    public Scope? Parent { get; } = parent;

    public IEnumerable<Symbol> Symbols => _symbols.Values;

    public bool TryDeclare(Symbol symbol) => _symbols.TryAdd(symbol.Name, symbol);

    public bool TryLookup(string name, [NotNullWhen(true)] out Symbol? symbol)
    {
        if (_symbols.TryGetValue(name, out symbol))
        {
            return true;
        }

        if (Parent is not null)
        {
            return Parent.TryLookup(name, out symbol);
        }

        symbol = null;
        return false;
    }
}
