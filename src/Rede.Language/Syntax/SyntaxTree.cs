using System.Collections.Immutable;
using Rede.Language.Analysis;
using Rede.Language.Diagnostics;
using Rede.Language.Text;

namespace Rede.Language.Syntax;

/// <summary>The parsed form of one source document, with its lexical and syntax diagnostics.</summary>
public sealed class SyntaxTree
{
    private SyntaxTree(SourceText source, LanguageVersion languageVersion, CompilationUnitSyntax root, ImmutableArray<Diagnostic> diagnostics)
    {
        Source = source;
        LanguageVersion = languageVersion;
        Root = root;
        Diagnostics = diagnostics;
    }

    public SourceText Source { get; }

    /// <summary>The language version the document was read as.</summary>
    public LanguageVersion LanguageVersion { get; }

    public CompilationUnitSyntax Root { get; }

    public ImmutableArray<Diagnostic> Diagnostics { get; }

    public static SyntaxTree Parse(SourceText source) => Parse(source, LanguageVersion.Latest);

    public static SyntaxTree Parse(SourceText source, LanguageVersion languageVersion)
    {
        var diagnostics = new DiagnosticBag();
        var root = new Parser(source, languageVersion, diagnostics).ParseCompilationUnit();
        return new SyntaxTree(source, languageVersion, root, diagnostics.ToImmutable());
    }

    public static SyntaxTree Parse(string text, string path = "<memory>") => Parse(SourceText.From(text, path));
}
