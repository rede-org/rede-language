using System.Collections.Immutable;
using System.Text;
using Rede.Language.Lexing;

namespace Rede.Language.Syntax;

/// <summary>G-QUAL-1: the wording of a qualifier, which is what stands after <c>this</c>, such as <c>is even</c>.</summary>
public sealed class QualifierPhrase
{
    internal QualifierPhrase(ImmutableArray<Token> words)
    {
        Words = [.. words.Select(w => w.Text)];
        Text = TextOf(words);
    }

    /// <summary>The words in order, where a comma is one too.</summary>
    public ImmutableArray<string> Words { get; }

    /// <summary>The words as they are read, with single spaces. Two phrases are the same if their texts are.</summary>
    public string Text { get; }

    public override string ToString() => Text;

    /// <summary>Tokens as readable text: with single spaces between them, but none before a comma.</summary>
    internal static string TextOf(IEnumerable<Token> tokens)
    {
        var builder = new StringBuilder();
        foreach (var token in tokens)
        {
            if (builder.Length > 0 && token.Kind != TokenKind.Comma)
            {
                builder.Append(' ');
            }

            builder.Append(token.Text);
        }

        return builder.ToString();
    }
}

/// <summary>
/// Every phrase that a program declares. Names and phrases are both words, so the parser needs them to tell where the words
/// of a value end and those of a qualifier begin (G-QUAL-2).
/// </summary>
internal sealed class QualifierPhrases
{
    private readonly ILookup<string, QualifierPhrase> _byFirstWord;

    private QualifierPhrases(IEnumerable<QualifierPhrase> phrases) => _byFirstWord = phrases.DistinctBy(p => p.Text).ToLookup(p => p.Words[0], StringComparer.Ordinal);

    public static QualifierPhrases None { get; } = new([]);

    public bool IsEmpty => _byFirstWord.Count == 0;

    public IEnumerable<QualifierPhrase> StartingWith(string word) => _byFirstWord[word];

    /// <summary>The phrases that these documents declare. An invalid one isn't used for reading anything.</summary>
    public static QualifierPhrases DeclaredIn(IEnumerable<CompilationUnitSyntax> documents) =>
        new(documents.SelectMany(d => d.Declarations).OfType<DataTypeDeclarationSyntax>().SelectMany(d => d.Qualifiers).Select(q => q.Phrase).OfType<QualifierPhrase>());
}
