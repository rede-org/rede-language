using System.Collections.Immutable;
using System.Text;
using Rede.Language.Analysis;
using Rede.Language.Text;

namespace Rede.Language.Lexing;

// Every token kind corresponds to an entry in .dev/Language/Glossary.md (rule IDs in Grammar.md).
public enum TokenKind
{
    /// <summary>An unexpected character (already diagnosed, RL0001).</summary>
    Bad,
    EndOfFile,

    /// <summary>A word (G-LEX-2): a letter or '_' followed by letters, digits or '_'. Names are made of words.</summary>
    Word,

    /// <summary>A number (G-LEX-3): digits, optionally followed by '.' and digits.</summary>
    Number,

    /// <summary>A string literal (G-LEX-4): text between double quotes. <see cref="Token.Value"/> is the decoded text.</summary>
    String,

    /// <summary>
    /// The beginning of a string with values in it (G-LEX-5), from its quote to the first <c>\(</c>. The tokens of the value
    /// follow. For this and the next two, <see cref="Token.Value"/> is the decoded text.
    /// </summary>
    StringStart,

    /// <summary>The text between two values in a string, from the <c>)</c> of one to the <c>\(</c> of the next.</summary>
    StringMiddle,

    /// <summary>
    /// The end of a string with values in it, from the last value's <c>)</c> to the closing quote. Every
    /// <see cref="StringStart"/> has one, which is empty if the line ends first.
    /// </summary>
    StringEnd,

    /// <summary><c>context</c></summary>
    ContextKeyword,

    /// <summary><c>record</c></summary>
    RecordKeyword,

    /// <summary><c>itself</c></summary>
    ItselfKeyword,

    /// <summary><c>operation</c></summary>
    OperationKeyword,

    /// <summary><c>when</c></summary>
    WhenKeyword,

    /// <summary><c>initialized</c></summary>
    InitializedKeyword,

    /// <summary><c>evaluate</c></summary>
    EvaluateKeyword,

    /// <summary><c>as</c></summary>
    AsKeyword,

    /// <summary><c>is</c>, a keyword since 0.2.0.</summary>
    IsKeyword,

    /// <summary><c>to</c>, a keyword since 0.2.0.</summary>
    ToKeyword,

    /// <summary><c>not</c>, a keyword since 0.2.0.</summary>
    NotKeyword,

    /// <summary><c>before</c>, a keyword since 0.3.0.</summary>
    BeforeKeyword,

    /// <summary><c>after</c>, a keyword since 0.3.0.</summary>
    AfterKeyword,

    /// <summary><c>all</c>, a keyword since 0.3.0.</summary>
    AllKeyword,

    /// <summary><c>with</c>, a keyword since 0.3.0.</summary>
    WithKeyword,

    /// <summary><c>without</c>, a keyword since 0.3.0.</summary>
    WithoutKeyword,

    /// <summary><c>default</c>, a keyword since 0.3.0.</summary>
    DefaultKeyword,

    /// <summary><c>this</c>, a keyword since 0.3.0.</summary>
    ThisKeyword,

    /// <summary><c>verify</c>, a keyword since 0.3.0.</summary>
    VerifyKeyword,

    /// <summary><c>always</c>, a keyword since 0.3.0.</summary>
    AlwaysKeyword,

    /// <summary><c>True</c>, a keyword since 0.3.0.</summary>
    TrueKeyword,

    /// <summary><c>False</c>, a keyword since 0.3.0.</summary>
    FalseKeyword,

    /// <summary><c>?</c> ends an operation's qualifications and introduces its logic.</summary>
    Question,

    /// <summary><c>&lt;</c> opens an operation's parameters, or the contexts evaluated together. In a condition, compares two values.</summary>
    LessThan,

    /// <summary><c>&gt;</c> closes what <c>&lt;</c> opened. In a condition, compares two values.</summary>
    GreaterThan,

    /// <summary><c>=</c> compares two values (G-OP-4).</summary>
    EqualsSign,

    /// <summary><c>&lt;=</c> compares two values (G-OP-4).</summary>
    LessThanOrEqual,

    /// <summary><c>&gt;=</c> compares two values (G-OP-4).</summary>
    GreaterThanOrEqual,

    /// <summary><c>&amp;&amp;</c>: both are <c>True</c> (G-VAL-10).</summary>
    AmpersandAmpersand,

    /// <summary><c>||</c>: at least one is <c>True</c> (G-VAL-10).</summary>
    BarBar,

    /// <summary><c>;</c> separates a context's or record's data and its qualifiers (G-QUAL-1).</summary>
    Semicolon,

    /// <summary><c>=&gt;</c> separates a qualifier's wording from its value (G-QUAL-1).</summary>
    Arrow,

    /// <summary><c>::</c> separates a declaration's name from its description.</summary>
    DoubleColon,

    /// <summary><c>:</c> ends a declaration's description.</summary>
    Colon,

    Comma,

    /// <summary><c>.</c> ends a declaration (a period between digits is part of a number instead).</summary>
    Period,

    /// <summary><c>[</c> opens a stand-in.</summary>
    OpenBracket,

    /// <summary><c>]</c> closes a stand-in.</summary>
    CloseBracket,

    /// <summary><c>{</c> opens several values for several data (G-IS-1).</summary>
    OpenBrace,

    /// <summary><c>}</c> closes what <c>{</c> opened.</summary>
    CloseBrace,

    /// <summary><c>(</c> opens a detail (G-VAL-6) or a group (G-VAL-7).</summary>
    OpenParenthesis,

    /// <summary><c>)</c> closes what <c>(</c> opened.</summary>
    CloseParenthesis,

    /// <summary><c>+</c> adds (G-VAL-7).</summary>
    Plus,

    /// <summary><c>-</c> subtracts, or makes what follows it negative (G-VAL-7).</summary>
    Minus,

    /// <summary><c>*</c> multiplies.</summary>
    Asterisk,

    /// <summary><c>/</c> divides.</summary>
    Slash,

    /// <summary><c>%</c> gives what is left over after dividing.</summary>
    Percent,

    /// <summary>A word inside a declaration's description (G-DATA-2). Only these are matched against type names.</summary>
    DescriptionWord,

    /// <summary>Any other character inside a declaration's description (punctuation, quotes, …). Ignored.</summary>
    DescriptionSymbol,
}

/// <summary>
/// A lexical token. <see cref="Value"/> holds a number's value (<see cref="Semantics.RedeNumber"/>) or a string's decoded text.
/// <see cref="IsMissing"/> marks a zero-width token the parser inserted during error recovery.
/// </summary>
/// <remarks>
/// Tokens are lossless: everything in the source that is not part of a token (whitespace, line breaks,
/// comments, and text the parser had to skip) is kept as trivia on the neighbouring tokens.
/// <see cref="Span"/> covers only the token's own text; <see cref="FullSpan"/> includes its trivia.
/// Trailing trivia runs up to and including the first line break after the token; everything else
/// is leading trivia of the next token.
/// </remarks>
public sealed record Token(TokenKind Kind, TextSpan Span, string Text, object? Value = null, bool IsMissing = false)
{
    public ImmutableArray<SyntaxTrivia> LeadingTrivia { get; init; } = [];

    public ImmutableArray<SyntaxTrivia> TrailingTrivia { get; init; } = [];

    public TextSpan FullSpan => TextSpan.FromBounds(
        LeadingTrivia.IsEmpty ? Span.Start : LeadingTrivia[0].Span.Start,
        TrailingTrivia.IsEmpty ? Span.End : TrailingTrivia[^1].Span.End);

    /// <summary>The token's text including its trivia, exactly as it appears in the source.</summary>
    public string ToFullString()
    {
        var builder = new StringBuilder();
        WriteTo(builder);
        return builder.ToString();
    }

    internal void WriteTo(StringBuilder builder)
    {
        foreach (var trivia in LeadingTrivia)
        {
            builder.Append(trivia.Text);
        }

        builder.Append(Text);
        foreach (var trivia in TrailingTrivia)
        {
            builder.Append(trivia.Text);
        }
    }
}

public enum SyntaxTriviaKind
{
    /// <summary>Spaces, tabs and other non-line-break whitespace, and a byte-order mark that begins the document.</summary>
    Whitespace,

    /// <summary>A single line break: <c>\n</c>, <c>\r\n</c> or <c>\r</c>.</summary>
    EndOfLine,

    /// <summary>
    /// A comment (G-LEX-1): text between backticks, delimiters included. May span lines; line breaks inside a
    /// comment are part of the comment, not separate <see cref="EndOfLine"/> trivia.
    /// </summary>
    Comment,

    /// <summary>
    /// Source text the parser could not use (an unexpected character, or a token skipped during error
    /// recovery). Already diagnosed; kept so the tree still reproduces the source exactly.
    /// </summary>
    SkippedText,
}

/// <summary>A piece of source text that is not part of any token. Spans are absolute positions.</summary>
public sealed record SyntaxTrivia(SyntaxTriviaKind Kind, TextSpan Span, string Text);

public static class TokenFacts
{
    /// <summary>Whether <paramref name="kind"/> compares two values (G-OP-4).</summary>
    public static bool IsComparison(TokenKind kind) => kind
        is TokenKind.EqualsSign or TokenKind.LessThan or TokenKind.GreaterThan or TokenKind.LessThanOrEqual or TokenKind.GreaterThanOrEqual;

    /// <summary>Whether a string's closing quote is missing (reported by the lexer, RL0002).</summary>
    public static bool IsUnclosedString(Token token)
    {
        if (token.Kind is not TokenKind.String and not TokenKind.StringEnd || token.IsMissing)
        {
            return false;
        }

        // The end of a string whose last value has no ')'.
        if (token.Kind == TokenKind.StringEnd && token.Text == "\"")
        {
            return false;
        }

        for (var i = 1; i < token.Text.Length; i++)
        {
            if (token.Text[i] == '\\')
            {
                i++;
            }
            else if (token.Text[i] == '"')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The keyword <paramref name="text"/> is in <paramref name="languageVersion"/>, or null for an ordinary word.
    /// Keywords are case-sensitive, and all but the two values of a <c>Bool</c> are lowercase: <c>Context</c> is an ordinary word.
    /// </summary>
    public static TokenKind? GetKeywordKind(string text, LanguageVersion languageVersion) => text switch
    {
        "context" => TokenKind.ContextKeyword,
        "record" => TokenKind.RecordKeyword,
        "itself" => TokenKind.ItselfKeyword,
        "operation" => TokenKind.OperationKeyword,
        "when" => TokenKind.WhenKeyword,
        "initialized" => TokenKind.InitializedKeyword,
        "evaluate" => TokenKind.EvaluateKeyword,
        "as" => TokenKind.AsKeyword,
        "is" when languageVersion >= LanguageVersion.V0_2_0 => TokenKind.IsKeyword,
        "to" when languageVersion >= LanguageVersion.V0_2_0 => TokenKind.ToKeyword,
        "not" when languageVersion >= LanguageVersion.V0_2_0 => TokenKind.NotKeyword,
        "before" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.BeforeKeyword,
        "after" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.AfterKeyword,
        "all" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.AllKeyword,
        "with" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.WithKeyword,
        "without" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.WithoutKeyword,
        "default" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.DefaultKeyword,
        "this" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.ThisKeyword,
        "verify" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.VerifyKeyword,
        "always" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.AlwaysKeyword,
        "True" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.TrueKeyword,
        "False" when languageVersion >= LanguageVersion.V0_3_0 => TokenKind.FalseKeyword,
        _ => null,
    };

    /// <summary>Whether <paramref name="kind"/> is a keyword that came after the first language version, and was a word before.</summary>
    public static bool IsLaterKeyword(TokenKind kind) => kind is >= TokenKind.IsKeyword and <= TokenKind.FalseKeyword;

    /// <summary>Whether this is a word, which may be a keyword elsewhere. The phrase of a qualifier can have any (G-QUAL-1).</summary>
    public static bool IsAnyWord(Token token) => token.Kind == TokenKind.Word || (token.Text.Length > 0 && char.IsLetter(token.Text[0]));

    /// <summary>The keywords that say what a declaration declares (G-PROG-1).</summary>
    public static bool IsDeclarationKindKeyword(TokenKind kind) =>
        kind is TokenKind.ContextKeyword or TokenKind.RecordKeyword or TokenKind.OperationKeyword;

    /// <summary>How a token kind is described in diagnostics.</summary>
    public static string GetDisplayName(TokenKind kind) => kind switch
    {
        TokenKind.EndOfFile => "end of file",
        TokenKind.Word => "a word",
        TokenKind.Number => "a number",
        TokenKind.ContextKeyword => "'context'",
        TokenKind.RecordKeyword => "'record'",
        TokenKind.ItselfKeyword => "'itself'",
        TokenKind.String or TokenKind.StringStart => "a string",
        TokenKind.StringMiddle or TokenKind.StringEnd => "the rest of a string",
        TokenKind.OperationKeyword => "'operation'",
        TokenKind.WhenKeyword => "'when'",
        TokenKind.InitializedKeyword => "'initialized'",
        TokenKind.EvaluateKeyword => "'evaluate'",
        TokenKind.AsKeyword => "'as'",
        TokenKind.IsKeyword => "'is'",
        TokenKind.ToKeyword => "'to'",
        TokenKind.NotKeyword => "'not'",
        TokenKind.BeforeKeyword => "'before'",
        TokenKind.AfterKeyword => "'after'",
        TokenKind.AllKeyword => "'all'",
        TokenKind.WithKeyword => "'with'",
        TokenKind.WithoutKeyword => "'without'",
        TokenKind.DefaultKeyword => "'default'",
        TokenKind.ThisKeyword => "'this'",
        TokenKind.VerifyKeyword => "'verify'",
        TokenKind.AlwaysKeyword => "'always'",
        TokenKind.TrueKeyword => "'True'",
        TokenKind.FalseKeyword => "'False'",
        TokenKind.Question => "'?'",
        TokenKind.LessThan => "'<'",
        TokenKind.GreaterThan => "'>'",
        TokenKind.EqualsSign => "'='",
        TokenKind.AmpersandAmpersand => "'&&'",
        TokenKind.BarBar => "'||'",
        TokenKind.Semicolon => "';'",
        TokenKind.Arrow => "'=>'",
        TokenKind.LessThanOrEqual => "'<='",
        TokenKind.GreaterThanOrEqual => "'>='",
        TokenKind.DoubleColon => "'::'",
        TokenKind.Colon => "':'",
        TokenKind.Comma => "','",
        TokenKind.Period => "'.'",
        TokenKind.OpenBracket => "'['",
        TokenKind.CloseBracket => "']'",
        TokenKind.OpenBrace => "'{'",
        TokenKind.CloseBrace => "'}'",
        TokenKind.OpenParenthesis => "'('",
        TokenKind.CloseParenthesis => "')'",
        TokenKind.Plus => "'+'",
        TokenKind.Minus => "'-'",
        TokenKind.Asterisk => "'*'",
        TokenKind.Slash => "'/'",
        TokenKind.Percent => "'%'",
        TokenKind.DescriptionWord or TokenKind.DescriptionSymbol => "description text",
        _ => kind.ToString(),
    };

    /// <summary>
    /// Describes a specific token as found in source, for "found X" messages. A keyword that was once an ordinary word
    /// is called one, since a name that contains it is the likely mistake.
    /// </summary>
    public static string Describe(Token token) => token.Kind switch
    {
        TokenKind.EndOfFile => "end of file",
        _ when IsLaterKeyword(token.Kind) => $"the keyword '{token.Text}'",
        _ => $"'{token.Text}'",
    };
}
