using System.Collections.Immutable;
using Rede.Language.Diagnostics;
using Rede.Language.Text;

namespace Rede.Language.Syntax;

/// <summary>The parsed form of one source document, with its lexical and syntax diagnostics.</summary>
public sealed class SyntaxTree
{
    private SyntaxTree(SourceText source, CompilationUnitSyntax root, ImmutableArray<Diagnostic> diagnostics)
    {
        Source = source;
        Root = root;
        Diagnostics = diagnostics;
    }

    public SourceText Source { get; }

    public CompilationUnitSyntax Root { get; }

    public ImmutableArray<Diagnostic> Diagnostics { get; }

    public static SyntaxTree Parse(SourceText source)
    {
        var diagnostics = new DiagnosticBag();
        var root = new Parser(source, diagnostics).ParseCompilationUnit();
        return new SyntaxTree(source, root, diagnostics.ToImmutable());
    }

    public static SyntaxTree Parse(string text, string path = "<memory>") => Parse(SourceText.From(text, path));
}
