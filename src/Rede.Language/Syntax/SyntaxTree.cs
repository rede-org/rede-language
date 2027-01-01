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

    /// <summary>Parses one document by itself. It can use the qualifiers that it declares, but not those of other documents.</summary>
    public static SyntaxTree Parse(SourceText source, LanguageVersion languageVersion)
    {
        var tree = Parse(source, languageVersion, QualifierPhrases.None);
        return tree.WithPhrases(QualifierPhrases.DeclaredIn([tree.Root]));
    }

    /// <summary>This document, read again with the qualifiers of its program (G-QUAL-2), if that can make a difference.</summary>
    internal SyntaxTree WithPhrases(QualifierPhrases phrases) =>
        phrases.IsEmpty || !LanguageFeatures.IsAvailable(LanguageFeature.Qualifiers, LanguageVersion) ? this : Parse(Source, LanguageVersion, phrases);

    /// <summary>Parses a document that can use the qualifiers with these phrases.</summary>
    internal static SyntaxTree Parse(SourceText source, LanguageVersion languageVersion, QualifierPhrases phrases)
    {
        var diagnostics = new DiagnosticBag();
        var root = new Parser(source, languageVersion, phrases, diagnostics).ParseCompilationUnit();
        return new SyntaxTree(source, languageVersion, root, diagnostics.ToImmutable());
    }

    public static SyntaxTree Parse(string text, string path = "<memory>") => Parse(SourceText.From(text, path));
}
