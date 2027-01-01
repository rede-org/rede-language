using System.Collections.Immutable;
using System.Text;
using Rede.Language.Lexing;
using Rede.Language.Text;

namespace Rede.Language.Syntax;

// The syntax tree records exactly what was written, including error-recovery placeholders (missing,
// zero-width tokens), and is LOSSLESS: every character of the source belongs to exactly one token or
// trivia, so CompilationUnitSyntax.ToFullString() reproduces the source text. Editing tools rely on
// this to turn edits of a program's model back into source without disturbing formatting or comments.
// The tree carries no meaning; the binder (Semantics) turns it into the analyzed IR.
//
// Every node must list ALL of its tokens, in source order, in DescendantTokens(); the round-trip tests
// catch any node that forgets one. Grammar rule IDs refer to .dev/Language/Grammar.md.

public abstract class SyntaxNode
{
    /// <summary>The node's text, excluding leading trivia of its first token and trailing trivia of its last.</summary>
    public virtual TextSpan Span
    {
        get
        {
            var tokens = DescendantTokens().Where(t => !t.IsMissing).ToList();
            return tokens.Count == 0
                ? new TextSpan(FullSpan.Start, 0)
                : TextSpan.FromBounds(tokens[0].Span.Start, tokens[^1].Span.End);
        }
    }

    /// <summary>Every token of the node, in source order (including missing, zero-width tokens).</summary>
    public abstract IEnumerable<Token> DescendantTokens();

    /// <summary>The node's text including all trivia.</summary>
    public TextSpan FullSpan
    {
        get
        {
            var tokens = DescendantTokens().ToList();
            return tokens.Count == 0 ? new TextSpan(0, 0) : TextSpan.FromBounds(tokens[0].FullSpan.Start, tokens[^1].FullSpan.End);
        }
    }

    /// <summary>The node's exact source text, including all trivia.</summary>
    public string ToFullString()
    {
        var builder = new StringBuilder();
        foreach (var token in DescendantTokens())
        {
            token.WriteTo(builder);
        }

        return builder.ToString();
    }

    /// <summary>Tokens of a separated list: <c>items[0], separators[0], items[1], …</c>.</summary>
    protected static IEnumerable<Token> Separated<T>(ImmutableArray<T> items, ImmutableArray<Token> separators)
        where T : SyntaxNode
    {
        for (var i = 0; i < items.Length; i++)
        {
            foreach (var token in items[i].DescendantTokens())
            {
                yield return token;
            }

            if (i < separators.Length)
            {
                yield return separators[i];
            }
        }
    }
}

/// <summary>G-PROG-1: a document is a sequence of declarations.</summary>
public sealed class CompilationUnitSyntax(ImmutableArray<DeclarationSyntax> declarations, Token endOfFile) : SyntaxNode
{
    public ImmutableArray<DeclarationSyntax> Declarations { get; } = declarations;
    public Token EndOfFile { get; } = endOfFile;

    public override IEnumerable<Token> DescendantTokens() =>
        Declarations.SelectMany(d => d.DescendantTokens()).Append(EndOfFile);
}

/// <summary>
/// G-NAME-1: one or more words on one line (e.g. <c>Console Message</c>, <c>first name</c>), or the keyword
/// <c>itself</c> where a data name is allowed. A missing name holds one zero-width token.
/// </summary>
public sealed class NameSyntax(ImmutableArray<Token> words) : SyntaxNode
{
    public ImmutableArray<Token> Words { get; } = words;

    /// <summary>The words joined by single spaces.</summary>
    public string Text => string.Join(' ', Words.Select(w => w.Text));

    public bool IsMissing => Words.All(w => w.IsMissing);

    public bool IsItself => Words is [{ Kind: TokenKind.ItselfKeyword }];

    public override IEnumerable<Token> DescendantTokens() => Words;
}

/// <summary>G-OP-7: <c>[Parent Name]</c> after an operation's name. There is one name, and the binder refuses more.</summary>
public sealed class ParentSyntax(Token openBracket, ImmutableArray<NameSyntax> names, ImmutableArray<Token> separators, Token closeBracket) : SyntaxNode
{
    public Token OpenBracket { get; } = openBracket;
    public ImmutableArray<NameSyntax> Names { get; } = names;
    public ImmutableArray<Token> Separators { get; } = separators;
    public Token CloseBracket { get; } = closeBracket;

    public override IEnumerable<Token> DescendantTokens() => Separated(Names, Separators).Prepend(OpenBracket).Append(CloseBracket);
}

/// <summary>
/// The shared head of every declaration: <c>name [ [parent] ] :: [description :]</c> followed by the keyword saying what
/// is declared. With no description, <see cref="Colon"/> is null (e.g. <c>Name :: operation …</c>).
/// </summary>
public abstract class DeclarationSyntax(
    ImmutableArray<Token> nameWords,
    ParentSyntax? parent,
    Token doubleColon,
    ImmutableArray<Token> description,
    Token? colon,
    Token kindKeyword) : SyntaxNode
{
    /// <summary>G-NAME-1: the words of the name, e.g. <c>Some</c>, <c>Num</c>.</summary>
    public ImmutableArray<Token> NameWords { get; } = nameWords;

    /// <summary>G-OP-7: the parent in brackets, or null. Only an operation can have one, which the binder checks.</summary>
    public ParentSyntax? Parent { get; } = parent;

    public Token DoubleColon { get; } = doubleColon;

    /// <summary>G-DATA-2: the description's prose tokens (<see cref="TokenKind.DescriptionWord"/> / <see cref="TokenKind.DescriptionSymbol"/>).</summary>
    public ImmutableArray<Token> Description { get; } = description;

    /// <summary>The ':' ending the description; null when the declaration has no description.</summary>
    public Token? Colon { get; } = colon;

    /// <summary><c>context</c>, <c>record</c> or <c>operation</c> (a missing token after a syntax error).</summary>
    public Token KindKeyword { get; } = kindKeyword;

    /// <summary>The declared name: its words joined by single spaces, e.g. <c>Some Num</c>.</summary>
    public string Name => string.Join(' ', NameWords.Select(w => w.Text));

    public TextSpan NameSpan => NameWords.IsEmpty
        ? new TextSpan(DoubleColon.Span.Start, 0)
        : TextSpan.FromBounds(NameWords[0].Span.Start, NameWords[^1].Span.End);

    protected IEnumerable<Token> HeadTokens()
    {
        foreach (var word in NameWords)
        {
            yield return word;
        }

        foreach (var token in Parent?.DescendantTokens() ?? [])
        {
            yield return token;
        }

        yield return DoubleColon;
        foreach (var token in Description)
        {
            yield return token;
        }

        if (Colon is not null)
        {
            yield return Colon;
        }

        yield return KindKeyword;
    }
}

/// <summary>G-DATA-1: <c>Name :: [description :] context [data names] { ; (qualifier | rule) } .</c> (or <c>record</c>).</summary>
public sealed class DataTypeDeclarationSyntax(
    ImmutableArray<Token> nameWords,
    ParentSyntax? parent,
    Token doubleColon,
    ImmutableArray<Token> description,
    Token? colon,
    Token kindKeyword,
    ImmutableArray<DataNameSyntax> dataNames,
    ImmutableArray<Token> separators,
    ImmutableArray<DataTypeMemberSyntax> members,
    Token period) : DeclarationSyntax(nameWords, parent, doubleColon, description, colon, kindKeyword)
{
    /// <summary>G-DATA-3: the data names, possibly empty.</summary>
    public ImmutableArray<DataNameSyntax> DataNames { get; } = dataNames;

    /// <summary>The commas between data names: <c>Separators[i]</c> follows <c>DataNames[i]</c>.</summary>
    public ImmutableArray<Token> Separators { get; } = separators;

    /// <summary>What follows the data, each after a <c>;</c>.</summary>
    public ImmutableArray<DataTypeMemberSyntax> Members { get; } = members;

    /// <summary>G-QUAL-1: the qualifiers, possibly none.</summary>
    public IEnumerable<QualifierSyntax> Qualifiers => Members.OfType<QualifierSyntax>();

    /// <summary>G-RULE-1: what always holds, possibly nothing.</summary>
    public IEnumerable<AlwaysSyntax> Rules => Members.OfType<AlwaysSyntax>();

    public Token Period { get; } = period;

    public bool IsRecord => KindKeyword.Kind == TokenKind.RecordKeyword;

    public override IEnumerable<Token> DescendantTokens() =>
        HeadTokens().Concat(Separated(DataNames, Separators)).Concat(Members.SelectMany(m => m.DescendantTokens())).Append(Period);
}

/// <summary>Something that a context or record states about itself, with the <c>;</c> before it.</summary>
public abstract class DataTypeMemberSyntax : SyntaxNode;

/// <summary>G-RULE-1: <c>; always value</c>.</summary>
public sealed class AlwaysSyntax(Token semicolon, Token alwaysKeyword, ExpressionSyntax value) : DataTypeMemberSyntax
{
    public Token Semicolon { get; } = semicolon;
    public Token AlwaysKeyword { get; } = alwaysKeyword;
    public ExpressionSyntax Value { get; } = value;
    public override IEnumerable<Token> DescendantTokens() => [Semicolon, AlwaysKeyword, .. Value.DescendantTokens()];
}

/// <summary>G-QUAL-1: <c>; this phrase : [names] =&gt; value</c>.</summary>
public sealed class QualifierSyntax(
    Token semicolon, Token thisKeyword, ImmutableArray<Token> words, QualifierPhrase? phrase, Token colon,
    ImmutableArray<NameSyntax> names, ImmutableArray<Token> separators, Token arrow, ExpressionSyntax value) : DataTypeMemberSyntax
{
    public Token Semicolon { get; } = semicolon;
    public Token ThisKeyword { get; } = thisKeyword;

    /// <summary>The words and commas of the phrase, as written.</summary>
    public ImmutableArray<Token> Words { get; } = words;

    /// <summary>The phrase they make, or null if it isn't valid, which the parser reports.</summary>
    public QualifierPhrase? Phrase { get; } = phrase;

    public Token Colon { get; } = colon;

    /// <summary>The names of the values that take the places of the types in the phrase.</summary>
    public ImmutableArray<NameSyntax> Names { get; } = names;

    public ImmutableArray<Token> Separators { get; } = separators;
    public Token Arrow { get; } = arrow;
    public ExpressionSyntax Value { get; } = value;

    public override IEnumerable<Token> DescendantTokens() => [Semicolon, ThisKeyword, .. Words, Colon, .. Separated(Names, Separators), Arrow, .. Value.DescendantTokens()];
}

/// <summary>G-DATA-3: a data name (words, or <c>itself</c>) with an optional stand-in default.</summary>
public sealed class DataNameSyntax(NameSyntax name, StandInSyntax? standIn) : SyntaxNode
{
    public NameSyntax Name { get; } = name;
    public StandInSyntax? StandIn { get; } = standIn;
    public bool IsItself => Name.IsItself;

    public override IEnumerable<Token> DescendantTokens() =>
        StandIn is null ? Name.DescendantTokens() : Name.DescendantTokens().Concat(StandIn.DescendantTokens());
}

/// <summary>G-DATA-4: <c>[ [-] number ]</c> or <c>[ string ]</c>, a value standing in as the default.</summary>
public sealed class StandInSyntax(Token openBracket, Token? minus, Token value, Token closeBracket) : SyntaxNode
{
    public Token OpenBracket { get; } = openBracket;
    public Token? Minus { get; } = minus;
    public Token Value { get; } = value;
    public Token CloseBracket { get; } = closeBracket;

    /// <summary>The source text of the value, including its sign, e.g. <c>-1</c>.</summary>
    public string ValueText => (Minus is null ? "" : "-") + Value.Text;

    public override IEnumerable<Token> DescendantTokens() =>
        Minus is null ? [OpenBracket, Value, CloseBracket] : [OpenBracket, Minus, Value, CloseBracket];
}

/// <summary>
/// G-OP-1: <c>Name :: [description :] operation [&lt;parameters&gt;] [qualifications] [? logic] .</c>
/// </summary>
public sealed class OperationDeclarationSyntax(
    ImmutableArray<Token> nameWords,
    ParentSyntax? parent,
    Token doubleColon,
    ImmutableArray<Token> description,
    Token? colon,
    Token operationKeyword,
    ParameterListSyntax? parameters,
    ImmutableArray<QualificationSyntax> qualifications,
    ImmutableArray<Token> qualificationSeparators,
    Token? question,
    ImmutableArray<StatementSyntax> statements,
    ImmutableArray<Token> statementSeparators,
    Token period) : DeclarationSyntax(nameWords, parent, doubleColon, description, colon, operationKeyword)
{
    /// <summary>G-OP-2: the parameters, or null when there are none.</summary>
    public ParameterListSyntax? Parameters { get; } = parameters;

    /// <summary>G-OP-3: the qualifications, separated by commas.</summary>
    public ImmutableArray<QualificationSyntax> Qualifications { get; } = qualifications;

    public ImmutableArray<Token> QualificationSeparators { get; } = qualificationSeparators;

    /// <summary>The '?' introducing the logic; null when the operation has no logic.</summary>
    public Token? Question { get; } = question;

    /// <summary>The operation logic: statements separated by commas.</summary>
    public ImmutableArray<StatementSyntax> Statements { get; } = statements;

    public ImmutableArray<Token> StatementSeparators { get; } = statementSeparators;

    public Token Period { get; } = period;

    public bool HasLogic => Question is not null;

    public override IEnumerable<Token> DescendantTokens()
    {
        var tokens = HeadTokens();
        if (Parameters is not null)
        {
            tokens = tokens.Concat(Parameters.DescendantTokens());
        }

        tokens = tokens.Concat(Separated(Qualifications, QualificationSeparators));
        if (Question is not null)
        {
            tokens = tokens.Append(Question);
        }

        return tokens.Concat(Separated(Statements, StatementSeparators)).Append(Period);
    }
}

/// <summary>G-OP-2: <c>&lt; name, name &gt;</c>, naming the contexts the operation requires, in description order.</summary>
public sealed class ParameterListSyntax(Token lessThan, ImmutableArray<NameSyntax> names, ImmutableArray<Token> separators, Token greaterThan) : SyntaxNode
{
    public Token LessThan { get; } = lessThan;
    public ImmutableArray<NameSyntax> Names { get; } = names;
    public ImmutableArray<Token> Separators { get; } = separators;
    public Token GreaterThan { get; } = greaterThan;

    public override IEnumerable<Token> DescendantTokens() =>
        Separated(Names, Separators).Prepend(LessThan).Append(GreaterThan);
}

/// <summary>G-OP-3: a qualification, part of an operation's "when".</summary>
public abstract class QualificationSyntax : SyntaxNode;

/// <summary>G-OP-3: <c>when initialized</c>, qualifying the operation when the application starts.</summary>
public sealed class WhenInitializedSyntax(Token whenKeyword, Token initializedKeyword) : QualificationSyntax
{
    public Token WhenKeyword { get; } = whenKeyword;
    public Token InitializedKeyword { get; } = initializedKeyword;
    public override IEnumerable<Token> DescendantTokens() => [WhenKeyword, InitializedKeyword];
}

/// <summary>G-OP-5: <c>before Operation Name</c> or <c>after Operation Name</c>, or with <c>all</c> instead of a name.</summary>
public sealed class OrderSyntax(Token keyword, Token? allKeyword, NameSyntax? name) : QualificationSyntax
{
    /// <summary><c>before</c> or <c>after</c>.</summary>
    public Token Keyword { get; } = keyword;

    public Token? AllKeyword { get; } = allKeyword;

    /// <summary>The other operation's name; null after <c>all</c>.</summary>
    public NameSyntax? Name { get; } = name;

    public override IEnumerable<Token> DescendantTokens() => AllKeyword is null ? Name!.DescendantTokens().Prepend(Keyword) : [Keyword, AllKeyword];
}

/// <summary>G-OP-6: <c>with Operation Name</c> or <c>without Operation Name</c>.</summary>
public sealed class DependenceSyntax(Token keyword, NameSyntax name) : QualificationSyntax
{
    /// <summary><c>with</c> or <c>without</c>.</summary>
    public Token Keyword { get; } = keyword;
    public NameSyntax Name { get; } = name;
    public override IEnumerable<Token> DescendantTokens() => Name.DescendantTokens().Prepend(Keyword);
}

/// <summary>G-RULE-2: <c>verify value</c>, which must hold when the operation is done.</summary>
public sealed class VerifySyntax(Token verifyKeyword, ExpressionSyntax value) : QualificationSyntax
{
    public Token VerifyKeyword { get; } = verifyKeyword;
    public ExpressionSyntax Value { get; } = value;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Prepend(VerifyKeyword);
}

/// <summary>G-OP-8: <c>default</c>. A <c>when</c> before it is a mistake, which the parser reports.</summary>
public sealed class DefaultSyntax(Token? whenKeyword, Token defaultKeyword) : QualificationSyntax
{
    public Token? WhenKeyword { get; } = whenKeyword;
    public Token DefaultKeyword { get; } = defaultKeyword;
    public override IEnumerable<Token> DescendantTokens() => WhenKeyword is null ? [DefaultKeyword] : [WhenKeyword, DefaultKeyword];
}

/// <summary>G-OP-4, G-VAL-10: <c>when value</c>, where the value must be a <c>Bool</c>.</summary>
public sealed class WhenConditionSyntax(Token whenKeyword, ExpressionSyntax value) : QualificationSyntax
{
    public Token WhenKeyword { get; } = whenKeyword;
    public ExpressionSyntax Value { get; } = value;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Prepend(WhenKeyword);
}

public abstract class StatementSyntax : SyntaxNode;

/// <summary>
/// G-IS-1: <c>target is value</c>. The target is a name (<see cref="InputExpressionSyntax"/>), one of its details
/// (<see cref="DetailExpressionSyntax"/>), several (<see cref="DetailsExpressionSyntax"/>), or missing.
/// </summary>
public sealed class ChangeStatementSyntax(ExpressionSyntax target, Token isKeyword, ExpressionSyntax value) : StatementSyntax
{
    public ExpressionSyntax Target { get; } = target;
    public Token IsKeyword { get; } = isKeyword;

    /// <summary>A value, or <see cref="ValuesExpressionSyntax"/> for several.</summary>
    public ExpressionSyntax Value { get; } = value;

    public override IEnumerable<Token> DescendantTokens() => Target.DescendantTokens().Append(IsKeyword).Concat(Value.DescendantTokens());
}

/// <summary>G-EVAL-1: <c>evaluate value</c>, or <c>evaluate &lt;value, value&gt;</c>.</summary>
public sealed class EvaluateStatementSyntax(Token evaluateKeyword, ExpressionSyntax target) : StatementSyntax
{
    public Token EvaluateKeyword { get; } = evaluateKeyword;
    public ExpressionSyntax Target { get; } = target;
    public override IEnumerable<Token> DescendantTokens() => Target.DescendantTokens().Prepend(EvaluateKeyword);
}

/// <summary>G-IS-2: <c>evaluate name is value</c>, which names a context and evaluates it.</summary>
public sealed class EvaluateNamedStatementSyntax(Token evaluateKeyword, ChangeStatementSyntax naming) : StatementSyntax
{
    public Token EvaluateKeyword { get; } = evaluateKeyword;

    /// <summary>The name and its value. The binder refuses any other target.</summary>
    public ChangeStatementSyntax Naming { get; } = naming;
    public override IEnumerable<Token> DescendantTokens() => Naming.DescendantTokens().Prepend(EvaluateKeyword);
}

/// <summary>A value. <paramref name="parts"/> are the values directly inside it.</summary>
public abstract class ExpressionSyntax(params ReadOnlySpan<ExpressionSyntax> parts) : SyntaxNode
{
    /// <summary>How many values are inside each other, this one included. The parser limits it, so later stages can recurse.</summary>
    public int Depth { get; } = DepthOf(parts);

    private static int DepthOf(ReadOnlySpan<ExpressionSyntax> parts)
    {
        var deepest = 0;
        foreach (var part in parts)
        {
            deepest = Math.Max(deepest, part.Depth);
        }

        return deepest + 1;
    }
}

/// <summary>G-VAL-1: a string literal.</summary>
public sealed class StringLiteralSyntax(Token literal) : ExpressionSyntax
{
    public Token Literal { get; } = literal;
    public string Value => (string?)Literal.Value ?? "";

    /// <summary>False when the closing quote is missing (already reported, RL0002).</summary>
    public bool IsTerminated => !TokenFacts.IsUnclosedString(Literal);

    public override IEnumerable<Token> DescendantTokens() => [Literal];
}

/// <summary>
/// G-VAL-5: <c>Type [value, name[value]]</c>, a new instance with some of its data. A type's name alone is an
/// <see cref="InputExpressionSyntax"/>, and <c>name[value]</c> for one of the data looks like an instance until it is bound.
/// </summary>
public sealed class InstanceExpressionSyntax(
    InputExpressionSyntax name, Token openBracket, ImmutableArray<ExpressionSyntax> values, ImmutableArray<Token> separators, Token closeBracket)
    : ExpressionSyntax(values.AsSpan())
{
    public InputExpressionSyntax Name { get; } = name;
    public Token OpenBracket { get; } = openBracket;
    public ImmutableArray<ExpressionSyntax> Values { get; } = values;
    public ImmutableArray<Token> Separators { get; } = separators;
    public Token CloseBracket { get; } = closeBracket;

    public override IEnumerable<Token> DescendantTokens() =>
        Name.DescendantTokens().Append(OpenBracket).Concat(Separated(Values, Separators)).Append(CloseBracket);
}

/// <summary>G-IS-1: <c>itself</c> as a value, which is what the data that is changed holds before the change.</summary>
public sealed class ItselfExpressionSyntax(Token itselfKeyword) : ExpressionSyntax
{
    public Token ItselfKeyword { get; } = itselfKeyword;
    public override IEnumerable<Token> DescendantTokens() => [ItselfKeyword];
}

/// <summary>G-IS-1: <c>value(name, name)</c>, several data of the same thing. Only the target of a change can be this.</summary>
public sealed class DetailsExpressionSyntax(
    ExpressionSyntax value, Token openParenthesis, ImmutableArray<NameSyntax> names, ImmutableArray<Token> separators, Token closeParenthesis)
    : ExpressionSyntax(value)
{
    public ExpressionSyntax Value { get; } = value;
    public Token OpenParenthesis { get; } = openParenthesis;
    public ImmutableArray<NameSyntax> Names { get; } = names;
    public ImmutableArray<Token> Separators { get; } = separators;
    public Token CloseParenthesis { get; } = closeParenthesis;

    public override IEnumerable<Token> DescendantTokens() =>
        Value.DescendantTokens().Append(OpenParenthesis).Concat(Separated(Names, Separators)).Append(CloseParenthesis);
}

/// <summary>G-IS-1: <c>{ value, value }</c>, a value for each of several data. Only a change can have this.</summary>
public sealed class ValuesExpressionSyntax(
    Token openBrace, ImmutableArray<ExpressionSyntax> values, ImmutableArray<Token> separators, Token closeBrace)
    : ExpressionSyntax(values.AsSpan())
{
    public Token OpenBrace { get; } = openBrace;
    public ImmutableArray<ExpressionSyntax> Values { get; } = values;
    public ImmutableArray<Token> Separators { get; } = separators;
    public Token CloseBrace { get; } = closeBrace;

    public override IEnumerable<Token> DescendantTokens() => Separated(Values, Separators).Prepend(OpenBrace).Append(CloseBrace);
}

/// <summary>G-LEX-5: a string with values in it. There is one more piece of text than there are values.</summary>
public sealed class TextExpressionSyntax(ImmutableArray<Token> pieces, ImmutableArray<ExpressionSyntax> values) : ExpressionSyntax(values.AsSpan())
{
    /// <summary>The text around the values: the string's start, what is between each two values, and its end.</summary>
    public ImmutableArray<Token> Pieces { get; } = pieces;
    public ImmutableArray<ExpressionSyntax> Values { get; } = values;

    /// <summary>False when the closing quote is missing (already reported, RL0002).</summary>
    public bool IsTerminated => !TokenFacts.IsUnclosedString(Pieces[^1]);

    public override IEnumerable<Token> DescendantTokens()
    {
        for (var i = 0; i < Pieces.Length; i++)
        {
            yield return Pieces[i];
            if (i < Values.Length)
            {
                foreach (var token in Values[i].DescendantTokens())
                {
                    yield return token;
                }
            }
        }
    }
}

/// <summary>G-VAL-1: a number, without its sign.</summary>
public sealed class NumberLiteralSyntax(Token literal) : ExpressionSyntax
{
    public Token Literal { get; } = literal;

    public override IEnumerable<Token> DescendantTokens() => [Literal];
}

/// <summary>G-VAL-9: <c>True</c> or <c>False</c>.</summary>
public sealed class BoolLiteralSyntax(Token literal) : ExpressionSyntax
{
    public Token Literal { get; } = literal;

    public bool Value => Literal.Kind == TokenKind.TrueKeyword;

    public override IEnumerable<Token> DescendantTokens() => [Literal];
}

/// <summary>G-VAL-7: <c>-value</c>.</summary>
public sealed class NegativeExpressionSyntax(Token minus, ExpressionSyntax value) : ExpressionSyntax(value)
{
    public Token Minus { get; } = minus;
    public ExpressionSyntax Value { get; } = value;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Prepend(Minus);
}

/// <summary>G-VAL-4: an input context, by the name the operation's parameters give it.</summary>
public sealed class InputExpressionSyntax(NameSyntax name) : ExpressionSyntax
{
    public NameSyntax Name { get; } = name;
    public override IEnumerable<Token> DescendantTokens() => Name.DescendantTokens();
}

/// <summary>G-VAL-7: <c>left operator right</c>, where the operator is <c>+</c>, <c>-</c>, <c>*</c>, <c>/</c> or <c>%</c>.</summary>
public sealed class BinaryExpressionSyntax(ExpressionSyntax left, Token operatorToken, ExpressionSyntax right) : ExpressionSyntax(left, right)
{
    public ExpressionSyntax Left { get; } = left;
    public Token Operator { get; } = operatorToken;
    public ExpressionSyntax Right { get; } = right;
    public override IEnumerable<Token> DescendantTokens() => Left.DescendantTokens().Append(Operator).Concat(Right.DescendantTokens());
}

/// <summary>
/// G-VAL-10: <c>left comparison right</c>. The comparison can be missing after a mistake, and then so is the right side. If more is
/// compared than two values, which the parser reports, the left side is a comparison too.
/// </summary>
public sealed class ComparisonExpressionSyntax(ExpressionSyntax left, Token comparison, ExpressionSyntax right) : ExpressionSyntax(left, right)
{
    public ExpressionSyntax Left { get; } = left;
    public Token Comparison { get; } = comparison;
    public ExpressionSyntax Right { get; } = right;
    public override IEnumerable<Token> DescendantTokens() => Left.DescendantTokens().Append(Comparison).Concat(Right.DescendantTokens());
}

/// <summary>G-QUAL-1, G-RULE-1: <c>this</c>, what a qualifier or a rule is about.</summary>
public sealed class ThisExpressionSyntax(Token thisKeyword) : ExpressionSyntax
{
    public Token ThisKeyword { get; } = thisKeyword;
    public override IEnumerable<Token> DescendantTokens() => [ThisKeyword];
}

/// <summary>G-QUAL-2: <c>value phrase</c>, a question about the value. Which type declares it, only the binder can say.</summary>
public sealed class QualifierUseSyntax(
    ExpressionSyntax value, QualifierPhrase phrase, ImmutableArray<ExpressionSyntax> arguments, ImmutableArray<Token> words) : ExpressionSyntax([value, .. arguments])
{
    public ExpressionSyntax Value { get; } = value;
    public QualifierPhrase Phrase { get; } = phrase;

    /// <summary>G-QUAL-3: the values in the places of the phrase's types, in order.</summary>
    public ImmutableArray<ExpressionSyntax> Arguments { get; } = arguments;

    /// <summary>Everything after <see cref="Value"/>, the tokens of the arguments included.</summary>
    public ImmutableArray<Token> Words { get; } = words;

    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Concat(Words);
}

/// <summary>A value and words after it that can only be meant as a qualifier, but aren't the phrase of any.</summary>
public sealed class UnknownQualifierSyntax(ExpressionSyntax value, ImmutableArray<Token> words) : ExpressionSyntax(value)
{
    public ExpressionSyntax Value { get; } = value;
    public ImmutableArray<Token> Words { get; } = words;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Concat(Words);
}

/// <summary>
/// G-QUAL-2: words that can be read in several ways, because what is a name and what is a phrase depends on the names that exist.
/// The binder chooses. Each reading has the same tokens.
/// </summary>
public sealed class AmbiguousExpressionSyntax(ImmutableArray<ExpressionSyntax> readings) : ExpressionSyntax(readings.AsSpan())
{
    public ImmutableArray<ExpressionSyntax> Readings { get; } = readings;
    public override IEnumerable<Token> DescendantTokens() => Readings[0].DescendantTokens();
}

/// <summary>G-VAL-10: <c>not value</c>.</summary>
public sealed class NotExpressionSyntax(Token notKeyword, ExpressionSyntax value) : ExpressionSyntax(value)
{
    public Token NotKeyword { get; } = notKeyword;
    public ExpressionSyntax Value { get; } = value;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Prepend(NotKeyword);
}

/// <summary>G-VAL-10: <c>left &amp;&amp; right</c> or <c>left || right</c>.</summary>
public sealed class LogicExpressionSyntax(ExpressionSyntax left, Token operatorToken, ExpressionSyntax right) : ExpressionSyntax(left, right)
{
    public ExpressionSyntax Left { get; } = left;
    public Token Operator { get; } = operatorToken;
    public ExpressionSyntax Right { get; } = right;
    public override IEnumerable<Token> DescendantTokens() => Left.DescendantTokens().Append(Operator).Concat(Right.DescendantTokens());
}

/// <summary>G-VAL-7: <c>(value)</c>, a value that is worked out before what is around it.</summary>
public sealed class ParenthesizedExpressionSyntax(Token openParenthesis, ExpressionSyntax value, Token closeParenthesis) : ExpressionSyntax(value)
{
    public Token OpenParenthesis { get; } = openParenthesis;
    public ExpressionSyntax Value { get; } = value;
    public Token CloseParenthesis { get; } = closeParenthesis;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Prepend(OpenParenthesis).Append(CloseParenthesis);
}

/// <summary>G-VAL-6: <c>value(name)</c>, one of the data inside a context or record.</summary>
public sealed class DetailExpressionSyntax(ExpressionSyntax value, Token openParenthesis, NameSyntax name, Token closeParenthesis)
    : ExpressionSyntax(value)
{
    public ExpressionSyntax Value { get; } = value;
    public Token OpenParenthesis { get; } = openParenthesis;

    /// <summary>The data's name. It may be <c>itself</c>, which the binder refuses.</summary>
    public NameSyntax Name { get; } = name;
    public Token CloseParenthesis { get; } = closeParenthesis;

    public override IEnumerable<Token> DescendantTokens() =>
        Value.DescendantTokens().Append(OpenParenthesis).Concat(Name.DescendantTokens()).Append(CloseParenthesis);
}

/// <summary>G-VAL-8: <c>value to Type</c>.</summary>
public sealed class ToExpressionSyntax(ExpressionSyntax value, Token toKeyword, NameSyntax target) : ExpressionSyntax(value)
{
    public ExpressionSyntax Value { get; } = value;
    public Token ToKeyword { get; } = toKeyword;
    public NameSyntax Target { get; } = target;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Append(ToKeyword).Concat(Target.DescendantTokens());
}

/// <summary>G-VAL-2: <c>value as Context Name</c>, treating a value as an instance of a context or record.</summary>
public sealed class AsExpressionSyntax(ExpressionSyntax value, Token asKeyword, NameSyntax target) : ExpressionSyntax(value)
{
    public ExpressionSyntax Value { get; } = value;
    public Token AsKeyword { get; } = asKeyword;
    public NameSyntax Target { get; } = target;
    public override IEnumerable<Token> DescendantTokens() => Value.DescendantTokens().Append(AsKeyword).Concat(Target.DescendantTokens());
}

/// <summary>G-VAL-3: <c>&lt;value, value&gt;</c>, the contexts one <c>evaluate</c> evaluates together.</summary>
public sealed class OperableExpressionSyntax(
    Token lessThan, ImmutableArray<ExpressionSyntax> contexts, ImmutableArray<Token> separators, Token greaterThan)
    : ExpressionSyntax(contexts.AsSpan())
{
    public Token LessThan { get; } = lessThan;
    public ImmutableArray<ExpressionSyntax> Contexts { get; } = contexts;
    public ImmutableArray<Token> Separators { get; } = separators;
    public Token GreaterThan { get; } = greaterThan;

    public override IEnumerable<Token> DescendantTokens() =>
        Separated(Contexts, Separators).Prepend(LessThan).Append(GreaterThan);
}

/// <summary>Inserted where a value was required but missing. Already diagnosed; has no tokens.</summary>
public sealed class MissingExpressionSyntax(int position) : ExpressionSyntax
{
    public override TextSpan Span => new(position, 0);
    public override IEnumerable<Token> DescendantTokens() => [];
}
