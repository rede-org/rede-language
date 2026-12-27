using System.Diagnostics.CodeAnalysis;
using Rede.Language.Ir;

namespace Rede.Language.Semantics;

/// <summary>
/// A named entity source code can refer to: a context, a record or an operation.
/// Symbol identity (<see cref="Id"/>) is preserved into the IR.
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
public abstract class DeclaredSymbol(string name, IrOrigin origin, Syntax.DeclarationSyntax syntax, Syntax.SyntaxTree tree)
    : Symbol(name, origin)
{
    public Syntax.DeclarationSyntax DeclarationSyntax { get; } = syntax;
    public Text.SourceText Source { get; } = tree.Source;

    /// <summary>The language version its document is written in.</summary>
    public Analysis.LanguageVersion LanguageVersion { get; } = tree.LanguageVersion;

    public Text.SourceLocation NameLocation => new(Source, DeclarationSyntax.NameSpan);
}

/// <summary>A declared context or record type (G-DATA-1).</summary>
public sealed class DataTypeSymbol(string name, IrOrigin origin, Syntax.DataTypeDeclarationSyntax syntax, Syntax.SyntaxTree tree)
    : DeclaredSymbol(name, origin, syntax, tree)
{
    public Syntax.DataTypeDeclarationSyntax Syntax { get; } = syntax;
    public bool IsRecord => Syntax.IsRecord;
    public RedeType Type => RedeType.Named(Id.ToString());
}

/// <summary>A declared operation (G-OP-1).</summary>
public sealed class OperationSymbol(string name, IrOrigin origin, Syntax.OperationDeclarationSyntax syntax, Syntax.SyntaxTree tree)
    : DeclaredSymbol(name, origin, syntax, tree)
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
