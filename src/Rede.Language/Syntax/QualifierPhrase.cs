using System.Collections.Immutable;
using System.Text;
using Rede.Language.Lexing;
using Rede.Language.Semantics;

namespace Rede.Language.Syntax;

/// <summary>A word or comma of a qualifier's phrase, or a type, in whose place a value is given (G-QUAL-3).</summary>
public readonly record struct QualifierPhrasePart(string Text, bool IsType)
{
    /// <summary>How many tokens it is: the name of a type can have several words.</summary>
    internal int Length => IsType ? Text.Count(c => c == ' ') + 1 : 1;
}

/// <summary>G-QUAL-1: the wording of a qualifier, which is what stands after <c>this</c>, such as <c>is even</c> or <c>matches Num and Num</c>.</summary>
public sealed class QualifierPhrase
{
    internal QualifierPhrase(ImmutableArray<Token> words, IReadOnlySet<string> typeNames)
    {
        Parts = PartsOf(words, typeNames);
        Text = TextOf(words);
        Key = string.Join(' ', Parts.Select(p => p.IsType ? "<type>" : p.Text));
    }

    public ImmutableArray<QualifierPhrasePart> Parts { get; }

    /// <summary>The phrase as it is declared, with single spaces.</summary>
    public string Text { get; }

    /// <summary>The phrase without saying which types it has. Two that have the same one are used in the same words.</summary>
    internal string Key { get; }

    /// <summary>The first type that has no word or comma before it, which a phrase can't have.</summary>
    internal QualifierPhrasePart? MisplacedType
    {
        get
        {
            for (var i = 0; i < Parts.Length; i++)
            {
                if (Parts[i].IsType && (i == 0 || Parts[i - 1].IsType))
                {
                    return Parts[i];
                }
            }

            return null;
        }
    }

    public override string ToString() => Text;

    /// <summary>As in a description, the longest name of a type is taken (G-DATA-2).</summary>
    private static ImmutableArray<QualifierPhrasePart> PartsOf(ImmutableArray<Token> words, IReadOnlySet<string> typeNames)
    {
        var parts = ImmutableArray.CreateBuilder<QualifierPhrasePart>();
        for (var i = 0; i < words.Length; i += parts[^1].Length)
        {
            string? type = null;
            var name = new StringBuilder();
            for (var end = i; end < words.Length && words[end].Kind != TokenKind.Comma && typeNames.Count > 0; end++)
            {
                name.Append(end > i ? " " : "").Append(words[end].Text);
                type = typeNames.Contains(name.ToString()) ? name.ToString() : type;
            }

            parts.Add(new(type ?? words[i].Text, type is not null));
        }

        return parts.ToImmutable();
    }

    /// <summary>Tokens as readable text: with single spaces between them, but none before a comma.</summary>
    private static string TextOf(ImmutableArray<Token> tokens)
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

    private QualifierPhrases(IEnumerable<QualifierPhrase> phrases, IReadOnlySet<string> typeNames)
    {
        _byFirstWord = phrases.DistinctBy(p => p.Key).ToLookup(p => p.Parts[0].Text, StringComparer.Ordinal);
        TypeNames = typeNames;
    }

    public static QualifierPhrases None { get; } = new([], new HashSet<string>());

    /// <summary>The names that are types in a phrase.</summary>
    public IReadOnlySet<string> TypeNames { get; }

    public bool IsEmpty => _byFirstWord.Count == 0 && TypeNames.Count == 0;

    public IEnumerable<QualifierPhrase> StartingWith(string word) => _byFirstWord[word];

    /// <summary>The phrases that these documents declare. An invalid one isn't used for reading anything.</summary>
    public static QualifierPhrases DeclaredIn(IEnumerable<CompilationUnitSyntax> documents)
    {
        var dataTypes = documents.SelectMany(d => d.Declarations).OfType<DataTypeDeclarationSyntax>().ToList();
        var words = dataTypes.SelectMany(d => d.Qualifiers).Where(q => q.Phrase is not null).Select(q => q.Words).ToList();
        if (words.Count == 0)
        {
            return None;
        }

        var typeNames = dataTypes.Select(d => d.Name).Concat(RedeType.BuiltIns.Select(t => t.Name)).Concat(RedeType.ReservedNames).ToHashSet(StringComparer.Ordinal);
        return new(words.Select(w => new QualifierPhrase(w, typeNames)).Where(p => p.MisplacedType is null), typeNames);
    }
}
