using System.Collections.Immutable;
using Rede.Language.Analysis;
using Rede.Language.Diagnostics;
using Rede.Language.Lexing;
using Rede.Language.Text;

namespace Rede.Language.Syntax;

/// <summary>
/// Recursive-descent parser for the grammar in .dev/Language/Grammar.md (rule IDs in comments).
/// Recovers from errors by inserting missing tokens so later stages always get a full tree, keeps every
/// skipped character as trivia (the tree is lossless), reports at most one diagnostic per source
/// position, and resynchronizes at declaration boundaries.
/// </summary>
internal sealed class Parser
{
    /// <summary>
    /// How many values can be inside each other. No one writes more by hand, and without a limit a long enough one would
    /// use up the stack.
    /// </summary>
    internal const int MaxValueDepth = 100;

    /// <summary>How many ways to read the same words are looked at. Two are already a mistake, unless only one of them is valid.</summary>
    private const int MaxReadings = 50;

    private readonly SourceText _source;
    private readonly LanguageVersion _languageVersion;
    private readonly DiagnosticBag _diagnostics;
    private readonly Token[] _tokens;
    private int _position;
    private int _lastErrorPosition = -1;

    /// <summary>How many groups in parentheses and values in strings are open, each of which is a level of recursion.</summary>
    private int _openGroups;

    /// <summary>
    /// Where the last string ends that has values and isn't closed. That was already reported (RL0002), and what is wrong
    /// before its end isn't another mistake.
    /// </summary>
    private int _unclosedStringEnd = -1;

    /// <summary>The qualifiers that values can use.</summary>
    private readonly QualifierPhrases _phrases;

    /// <summary>Where this parser stops, and the token it finds there. Only a parser that tries one reading stops early.</summary>
    private readonly int _end;
    private readonly Token? _endToken;

    /// <summary>What <see cref="TryParseSum"/> has found, by where the value starts and ends.</summary>
    private readonly Dictionary<(int Start, int End), ExpressionSyntax?> _triedSums;

    /// <summary>Whether something was wrong. A parser that tries a reading then gives up, without having changed any token.</summary>
    private bool _hasFailed;

    private CommaUse _commaUse;
    private int _noDeclarationBefore; // tokens before this index are known not to start a declaration

    /// <summary>What a comma after the current value separates.</summary>
    private enum CommaUse
    {
        Nothing,
        Values,
        Qualifications,
        Statements,
    }

    public Parser(SourceText source, LanguageVersion languageVersion, QualifierPhrases phrases, DiagnosticBag diagnostics)
    {
        _source = source;
        _languageVersion = languageVersion;
        _diagnostics = diagnostics;

        // Bad tokens were already diagnosed by the lexer and the grammar never consumes them. To stay
        // lossless, each becomes skipped-text trivia on the following token (there always is one: EOF).
        var tokens = new List<Token>();
        var pending = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        foreach (var token in Lexer.Lex(source, languageVersion, diagnostics))
        {
            if (token.Kind == TokenKind.Bad)
            {
                pending.AddRange(AsSkippedTrivia(token));
                continue;
            }

            tokens.Add(pending.Count == 0 ? token : PrependTrivia(token, pending.ToImmutable()));
            pending.Clear();
        }

        _tokens = [.. tokens];
        _end = _tokens.Length - 1;
        _phrases = phrases;
        _triedSums = [];
    }

    /// <summary>A parser that tries to read the tokens from <paramref name="start"/> up to <paramref name="end"/>.</summary>
    private Parser(Parser parser, int start, int end)
    {
        _source = parser._source;
        _languageVersion = parser._languageVersion;
        _diagnostics = [];
        _tokens = parser._tokens;
        _phrases = parser._phrases;
        _triedSums = parser._triedSums;
        _openGroups = parser._openGroups;
        _commaUse = parser._commaUse;
        _position = start;
        _end = end;
        _endToken = new Token(TokenKind.EndOfFile, new TextSpan(_tokens[end].FullSpan.Start, 0), string.Empty);
    }

    private static ImmutableArray<SyntaxTrivia> AsSkippedTrivia(Token token) =>
        [.. token.LeadingTrivia, new SyntaxTrivia(SyntaxTriviaKind.SkippedText, token.Span, token.Text), .. token.TrailingTrivia];

    private static Token PrependTrivia(Token token, ImmutableArray<SyntaxTrivia> trivia) =>
        token with { LeadingTrivia = [.. trivia, .. token.LeadingTrivia] };

    private Token Current => Peek(0);

    private Token Peek(int offset) => _position + offset < _end ? _tokens[_position + offset] : _endToken ?? _tokens[_end];

    private Token NextToken()
    {
        var current = Current;
        if (_position < _end)
        {
            _position++;
        }

        return current;
    }

    /// <summary>
    /// Skips tokens during error recovery until <paramref name="stop"/> holds (it must at the end of the file), keeping
    /// their text as trivia. <paramref name="report"/> reports each one.
    /// </summary>
    private void SkipTokensUntil(Func<bool> stop, Action? report = null)
    {
        if (_endToken is not null && !stop())
        {
            _hasFailed = true;
            _position = _end;
            return;
        }

        var skipped = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        while (!stop())
        {
            report?.Invoke();
            skipped.AddRange(AsSkippedTrivia(Current));
            _position++;
        }

        if (skipped.Count > 0)
        {
            _tokens[_position] = PrependTrivia(Current, skipped.ToImmutable());
        }
    }

    private Token Match(TokenKind kind) =>
        Current.Kind == kind ? NextToken() : Missing(kind, DiagnosticDescriptors.ExpectedToken, TokenFacts.GetDisplayName(kind));

    /// <summary>
    /// Reports that <paramref name="kind"/> was expected and returns a zero-width missing token. The report
    /// points right after the previous token's text (where a reader expects the missing piece); the token
    /// itself sits after the previous token's trailing trivia, keeping the tree's pieces in source order.
    /// </summary>
    private Token Missing(TokenKind kind, DiagnosticDescriptor descriptor, string? expected = null)
    {
        // An unclosed string (RL0002) takes the rest of its line with it, so what is missing after it isn't another mistake.
        if (_position > 0 && TokenFacts.IsUnclosedString(_tokens[_position - 1]))
        {
            _lastErrorPosition = Current.Span.Start;
        }

        var reportAt = _position > 0 ? _tokens[_position - 1].Span.End : Current.Span.Start;
        object?[] args = expected is null ? [TokenFacts.Describe(Current)] : [expected, TokenFacts.Describe(Current)];
        Report(descriptor, new TextSpan(reportAt, 0), args);
        return new Token(kind, new TextSpan(Current.FullSpan.Start, 0), string.Empty, IsMissing: true);
    }

    /// <summary>Reports at <paramref name="span"/>, at most once per current-token position.</summary>
    private void Report(DiagnosticDescriptor descriptor, TextSpan span, params object?[] args)
    {
        _hasFailed = true;
        if (Current.Span.Start == _lastErrorPosition || _position <= _unclosedStringEnd)
        {
            return;
        }

        _lastErrorPosition = Current.Span.Start;
        _diagnostics.Report(descriptor, new SourceLocation(_source, span), args);
    }

    /// <summary>G-PROG-1: a document is any number of declarations.</summary>
    public CompilationUnitSyntax ParseCompilationUnit()
    {
        var declarations = ImmutableArray.CreateBuilder<DeclarationSyntax>();
        while (Current.Kind != TokenKind.EndOfFile)
        {
            if (Current.Kind == TokenKind.Word)
            {
                declarations.Add(ParseDeclaration());
            }
            else
            {
                SkipTokensUntil(
                    () => Current.Kind is TokenKind.EndOfFile or TokenKind.Word,
                    () => Report(DiagnosticDescriptors.ExpectedDeclaration, Current.Span, TokenFacts.Describe(Current)));
            }
        }

        return new CompilationUnitSyntax(declarations.ToImmutable(), Current);
    }

    /// <summary>True when the upcoming tokens are a name, perhaps with a parent, followed by '::', i.e. a new declaration starts here.</summary>
    private bool AtDeclarationStart()
    {
        if (_position < _noDeclarationBefore)
        {
            return false;
        }

        var offset = 0;
        while (Peek(offset).Kind == TokenKind.Word && (offset == 0 || !LineBreakBetween(Peek(offset - 1), Peek(offset))))
        {
            offset++;
        }

        if (offset > 0 && Peek(offset + ParentLength(offset)).Kind == TokenKind.DoubleColon)
        {
            return true;
        }

        // No word on this line can start one either. Remembering that keeps long lines of stray words fast.
        _noDeclarationBefore = _position + offset;
        return false;
    }

    /// <summary>
    /// G-OP-7: how many tokens from <paramref name="offset"/> on are a parent in brackets: names on the same line as what comes
    /// before, with a '::' after them. 0 if that isn't what they are.
    /// </summary>
    private int ParentLength(int offset)
    {
        if (Peek(offset).Kind != TokenKind.OpenBracket)
        {
            return 0;
        }

        for (var end = offset; !LineBreakBetween(Peek(end - 1), Peek(end)); end++)
        {
            if (Peek(end).Kind == TokenKind.CloseBracket)
            {
                return Peek(end + 1).Kind == TokenKind.DoubleColon ? end + 1 - offset : 0;
            }

            // The ']' is missing.
            if (Peek(end).Kind == TokenKind.DoubleColon)
            {
                return end - offset;
            }

            if (end > offset && Peek(end).Kind is not TokenKind.Word and not TokenKind.Comma && !TokenFacts.IsLaterKeyword(Peek(end).Kind))
            {
                return 0;
            }
        }

        return 0;
    }

    /// <summary>G-NAME-1: a name is written on one line, so a line break between two words ends a name.</summary>
    private static bool LineBreakBetween(Token previous, Token next) =>
        previous.TrailingTrivia.Concat(next.LeadingTrivia).Any(t =>
            t.Kind == SyntaxTriviaKind.EndOfLine || (t.Kind is SyntaxTriviaKind.Comment or SyntaxTriviaKind.SkippedText && t.Text.AsSpan().ContainsAny('\r', '\n')));

    /// <summary>
    /// G-PROG-1: <c>name [ [parent] ] :: [description :] kind …</c>, where the kind keyword (<c>context</c>, <c>record</c>,
    /// <c>operation</c>) decides the rest. A declaration whose first word after '::' is a kind keyword has no
    /// description (the lexer handles that).
    /// </summary>
    private DeclarationSyntax ParseDeclaration()
    {
        // G-NAME-1: one or more words, on one line.
        var nameWords = ImmutableArray.CreateBuilder<Token>();
        do
        {
            nameWords.Add(NextToken());
        }
        while (Current.Kind == TokenKind.Word && !LineBreakBetween(nameWords[^1], Current));

        TakeKeywordsInName(nameWords);
        var parent = ParentLength(0) > 0 ? ParseParent() : null;
        var doubleColon = Match(TokenKind.DoubleColon);

        // G-DATA-2: the lexer delivers the description as prose tokens up to the next ':'.
        var descriptionStart = _position;
        while (Current.Kind is TokenKind.DescriptionWord or TokenKind.DescriptionSymbol)
        {
            NextToken();
        }

        // A '::' inside the description means this declaration is missing its ':' and the next declaration
        // has begun: the description words just before '::' on the same line are that declaration's name.
        if (doubleColon is { IsMissing: false } && Current.Kind == TokenKind.DoubleColon)
        {
            var nameStart = ParentStartInDescription(descriptionStart);
            while (nameStart > descriptionStart
                && _tokens[nameStart - 1].Kind == TokenKind.DescriptionWord
                && !LineBreakBetween(_tokens[nameStart - 1], _tokens[nameStart]))
            {
                nameStart--;
            }

            for (var i = nameStart; i < _position; i++)
            {
                _tokens[i] = _tokens[i] with
                {
                    Kind = _tokens[i].Text switch
                    {
                        "[" => TokenKind.OpenBracket,
                        "]" => TokenKind.CloseBracket,
                        "," => TokenKind.Comma,
                        _ => TokenKind.Word,
                    },
                };
            }

            _position = nameStart;
        }

        var description = _tokens.AsSpan(descriptionStart, _position - descriptionStart).ToImmutableArray();

        // No description: the kind keyword follows '::' directly, without a ':'.
        Token? colon = description.IsEmpty && TokenFacts.IsDeclarationKindKeyword(Current.Kind) && !doubleColon.IsMissing
            ? null
            : Match(TokenKind.Colon);

        switch (Current.Kind)
        {
            case TokenKind.OperationKeyword:
                return ParseOperationRest(nameWords.ToImmutable(), parent, doubleColon, description, colon, NextToken());
            case TokenKind.ContextKeyword or TokenKind.RecordKeyword:
                return ParseDataTypeRest(nameWords.ToImmutable(), parent, doubleColon, description, colon, NextToken());
            default:
                var missingKind = Missing(TokenKind.ContextKeyword, DiagnosticDescriptors.ExpectedDeclarationKind);
                return ParseDataTypeRest(nameWords.ToImmutable(), parent, doubleColon, description, colon, missingKind);
        }
    }

    /// <summary>G-OP-7: <c>[ name ]</c>. Several names are read too, so that it is one mistake.</summary>
    private ParentSyntax ParseParent()
    {
        var open = NextToken();
        var names = ImmutableArray.CreateBuilder<NameSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        names.Add(ParseName(DiagnosticDescriptors.ExpectedName));
        while (Current.Kind == TokenKind.Comma)
        {
            separators.Add(NextToken());
            names.Add(ParseName(DiagnosticDescriptors.ExpectedName));
        }

        return new ParentSyntax(open, names.ToImmutable(), separators.ToImmutable(), Match(TokenKind.CloseBracket));
    }

    /// <summary>
    /// Where a parent in brackets starts that was read as the end of a description, right before the current '::'. If there is
    /// none, that is the current position. What is between the brackets has to be a name for the parser to read it as one.
    /// </summary>
    private int ParentStartInDescription(int descriptionStart)
    {
        if (_position == descriptionStart || _tokens[_position - 1].Text != "]")
        {
            return _position;
        }

        for (var start = _position - 1; start > descriptionStart && !LineBreakBetween(_tokens[start - 1], _tokens[start]); start--)
        {
            switch (_tokens[start - 1])
            {
                case { Text: "[" }:
                    // With nothing before it, it isn't after a name.
                    return start - 1 > descriptionStart && _tokens[start - 2].Kind == TokenKind.DescriptionWord ? start - 1 : _position;

                case { Kind: TokenKind.DescriptionSymbol, Text: not "," }:
                    return _position;
            }
        }

        return _position;
    }

    /// <summary>
    /// G-LEX-2: a name from an older language version may contain a word that is a keyword now. That is one mistake, so it is reported
    /// once, and the words up to '::' still become the name.
    /// </summary>
    private void TakeKeywordsInName(ImmutableArray<Token>.Builder nameWords)
    {
        var length = 0;
        while ((Peek(length).Kind == TokenKind.Word || TokenFacts.IsLaterKeyword(Peek(length).Kind))
            && !LineBreakBetween(length == 0 ? nameWords[^1] : Peek(length - 1), Peek(length)))
        {
            length++;
        }

        if (length > 0 && Peek(length + ParentLength(length)).Kind == TokenKind.DoubleColon)
        {
            Report(DiagnosticDescriptors.ExpectedToken, Current.Span, TokenFacts.GetDisplayName(TokenKind.DoubleColon), TokenFacts.Describe(Current));
            nameWords.AddRange(_tokens.AsSpan(_position, length));
            _position += length;
        }
    }

    /// <summary>G-DATA-1: the rest of <c>name :: [description :] (context | record) [data-names] { ; (qualifier | rule) } .</c></summary>
    private DataTypeDeclarationSyntax ParseDataTypeRest(
        ImmutableArray<Token> nameWords, ParentSyntax? parent, Token doubleColon, ImmutableArray<Token> description, Token? colon, Token kindKeyword)
    {
        // G-DATA-3: optional data names, separated by commas.
        var dataNames = ImmutableArray.CreateBuilder<DataNameSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        if (Current.Kind is TokenKind.Word or TokenKind.ItselfKeyword or TokenKind.OpenBracket or TokenKind.Comma && !AtDeclarationStart())
        {
            dataNames.Add(ParseDataName());
            while (Current.Kind == TokenKind.Comma)
            {
                separators.Add(NextToken());
                dataNames.Add(ParseDataName());
            }
        }

        var members = ImmutableArray.CreateBuilder<DataTypeMemberSyntax>();
        while (Current.Kind == TokenKind.Semicolon)
        {
            var semicolon = NextToken();
            members.Add(AtLaterKeyword("always", TokenKind.AlwaysKeyword)
                ? new AlwaysSyntax(semicolon, NextToken(), ParseMemberValue())
                : ParseQualifier(semicolon));
        }

        var period = MatchTerminator();
        return new DataTypeDeclarationSyntax(
            nameWords, parent, doubleColon, description, colon, kindKeyword, dataNames.ToImmutable(), separators.ToImmutable(), members.ToImmutable(), period);
    }

    /// <summary>G-QUAL-1: <c>; this phrase : [names] =&gt; value</c></summary>
    private QualifierSyntax ParseQualifier(Token semicolon)
    {
        var thisKeyword = AtLaterKeyword("this", TokenKind.ThisKeyword)
            ? NextToken()
            : Missing(TokenKind.ThisKeyword, DiagnosticDescriptors.ExpectedToken, TokenFacts.GetDisplayName(TokenKind.ThisKeyword));
        var words = ImmutableArray.CreateBuilder<Token>();
        var isValid = !thisKeyword.IsMissing;
        while ((TokenFacts.IsAnyWord(Current) || Current.Kind == TokenKind.Comma) && !AtDeclarationStart())
        {
            // A comma stands between two words.
            if (isValid && Current.Kind == TokenKind.Comma && (words.Count == 0 || words[^1].Kind == TokenKind.Comma || !TokenFacts.IsAnyWord(Peek(1))))
            {
                Report(DiagnosticDescriptors.InvalidPhrase, Current.Span, "a comma without a word on each side");
                isValid = false;
            }

            words.Add(NextToken());
        }

        if (isValid && (words.Count == 0 || Current.Kind is not TokenKind.Colon and not TokenKind.Arrow))
        {
            Report(DiagnosticDescriptors.InvalidPhrase, Current.Span, TokenFacts.Describe(Current));
            isValid = false;
            SkipTokensUntil(() => Current.Kind is TokenKind.Colon or TokenKind.Arrow || AtMemberEnd());
        }

        var phrase = isValid ? new QualifierPhrase(words.ToImmutable(), _phrases.TypeNames) : null;
        if (phrase?.MisplacedType is { } type)
        {
            // The words are read only when it is known which of them are types.
            Report(DiagnosticDescriptors.InvalidPhrase, TextSpan.FromBounds(words[0].Span.Start, words[^1].Span.End),
                $"the type '{type.Text}' without a word or a comma before it");
            phrase = null;
        }

        var colon = Match(TokenKind.Colon);
        var names = ImmutableArray.CreateBuilder<NameSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        if (phrase?.Parts.Any(p => p.IsType) != false && Current.Kind == TokenKind.Word)
        {
            names.Add(ParseName(DiagnosticDescriptors.ExpectedName));
            while (Current.Kind == TokenKind.Comma)
            {
                separators.Add(NextToken());
                names.Add(ParseName(DiagnosticDescriptors.ExpectedName));
            }
        }
        else if (Current.Kind != TokenKind.Arrow && ArrowFollows())
        {
            Report(DiagnosticDescriptors.QualifierWithoutParameters, Current.Span);
            SkipTokensUntil(() => Current.Kind == TokenKind.Arrow);
        }

        var arrow = Match(TokenKind.Arrow);
        return new QualifierSyntax(semicolon, thisKeyword, words.ToImmutable(), phrase, colon, names.ToImmutable(), separators.ToImmutable(), arrow, ParseMemberValue());
    }

    private ExpressionSyntax ParseMemberValue()
    {
        var value = ParseWithin(CommaUse.Nothing, ParseExpression);
        if (!AtMemberEnd())
        {
            // The qualifiers after this must be found even while their phrases, which this value may use, aren't known.
            Report(DiagnosticDescriptors.ExpectedToken, Current.Span, "';' or '.'", TokenFacts.Describe(Current));
            SkipTokensUntil(AtMemberEnd);
        }

        return value;
    }

    private bool AtMemberEnd() => Current.Kind is TokenKind.Semicolon or TokenKind.Period or TokenKind.EndOfFile || AtDeclarationStart();

    /// <summary>Whether this qualifier has a '=&gt;' further on.</summary>
    private bool ArrowFollows()
    {
        var offset = 0;
        while (Peek(offset).Kind is not TokenKind.Semicolon and not TokenKind.Period and not TokenKind.EndOfFile and not TokenKind.DoubleColon and not TokenKind.Arrow)
        {
            offset++;
        }

        return Peek(offset).Kind == TokenKind.Arrow;
    }

    private T ParseWithin<T>(CommaUse commaUse, Func<T> parse)
    {
        var outer = _commaUse;
        _commaUse = commaUse;
        var result = parse();
        _commaUse = outer;
        return result;
    }

    /// <summary>
    /// The '.' ending a declaration. Anything left before it is reported once and kept as skipped trivia,
    /// but never the start of the next declaration (so a missing '.' doesn't swallow it).
    /// </summary>
    private Token MatchTerminator(DiagnosticDescriptor? descriptor = null)
    {
        if (Current.Kind is not TokenKind.Period and not TokenKind.EndOfFile && !AtDeclarationStart())
        {
            if (descriptor is null)
            {
                Missing(TokenKind.Period, DiagnosticDescriptors.ExpectedToken, TokenFacts.GetDisplayName(TokenKind.Period));
            }
            else
            {
                Report(descriptor, Current.Span, TokenFacts.Describe(Current));
            }

            SkipTokensUntil(() => Current.Kind is TokenKind.Period or TokenKind.EndOfFile || AtDeclarationStart());
        }

        return Match(TokenKind.Period);
    }

    /// <summary>G-DATA-3: a name (words, or <c>itself</c>), optionally followed by a stand-in (G-DATA-4).</summary>
    private DataNameSyntax ParseDataName()
    {
        var name = Current.Kind == TokenKind.ItselfKeyword
            ? new NameSyntax([NextToken()])
            : ParseName(DiagnosticDescriptors.ExpectedDataName);

        return new DataNameSyntax(name, Current.Kind == TokenKind.OpenBracket ? ParseStandIn() : null);
    }

    /// <summary>G-NAME-1: one or more words on one line; reports <paramref name="descriptor"/> if there are none.</summary>
    private NameSyntax ParseName(DiagnosticDescriptor descriptor)
    {
        if (Current.Kind != TokenKind.Word)
        {
            return new NameSyntax([Missing(TokenKind.Word, descriptor)]);
        }

        var words = ImmutableArray.CreateBuilder<Token>();
        do
        {
            words.Add(NextToken());
        }
        while (Current.Kind == TokenKind.Word && !LineBreakBetween(words[^1], Current) && !AtDeclarationStart());

        return new NameSyntax(words.ToImmutable());
    }

    /// <summary>G-DATA-4: <c>[ [-] number ]</c>, <c>[ string ]</c>, <c>[ True ]</c> or <c>[ False ]</c>.</summary>
    private StandInSyntax ParseStandIn()
    {
        var open = NextToken();
        var minus = Current.Kind == TokenKind.Minus ? NextToken() : null;
        if (Current.Kind == TokenKind.StringStart)
        {
            var end = EndOfString(_position + 1);
            Report(DiagnosticDescriptors.StandInWithValues, TextSpan.FromBounds(Current.Span.Start, _tokens[end].Span.End));
            var missing = Missing(TokenKind.Number, DiagnosticDescriptors.ExpectedStandInValue);
            SkipTokensUntil(() => _position > end || Current.Kind == TokenKind.EndOfFile);
            if (TokenFacts.IsUnclosedString(_tokens[end]))
            {
                _lastErrorPosition = Current.Span.Start;
            }

            return new StandInSyntax(open, minus, missing, Match(TokenKind.CloseBracket));
        }

        var value = Current.Kind == TokenKind.Number
            || (minus is null && (Current.Kind == TokenKind.String || AtLaterKeyword("True", TokenKind.TrueKeyword) || AtLaterKeyword("False", TokenKind.FalseKeyword)))
            ? NextToken()
            : Missing(TokenKind.Number, DiagnosticDescriptors.ExpectedStandInValue);
        var close = Match(TokenKind.CloseBracket);
        return new StandInSyntax(open, minus, value, close);
    }

    /// <summary>G-OP-1: the rest of <c>name :: [description :] operation [&lt;parameters&gt;] [qualifications] [? logic] .</c></summary>
    private OperationDeclarationSyntax ParseOperationRest(
        ImmutableArray<Token> nameWords, ParentSyntax? parent, Token doubleColon, ImmutableArray<Token> description, Token? colon, Token operationKeyword)
    {
        var parameters = Current.Kind == TokenKind.LessThan ? ParseParameters() : null;

        // G-OP-3: qualifications, separated by commas.
        var qualifications = ImmutableArray.CreateBuilder<QualificationSyntax>();
        var qualificationSeparators = ImmutableArray.CreateBuilder<Token>();
        if (AtQualification())
        {
            qualifications.Add(ParseQualification());
            while (Current.Kind == TokenKind.Comma)
            {
                qualificationSeparators.Add(NextToken());
                qualifications.Add(ParseQualification());
            }
        }

        // G-OP-1: parameters or a qualification must say when the operation occurs, unless a parent does (G-OP-7).
        if (parent is null && parameters is null && qualifications.Count == 0
            && (Current.Kind is TokenKind.Question or TokenKind.Period or TokenKind.EndOfFile || AtDeclarationStart()))
        {
            var afterPrevious = new TextSpan(_tokens[_position - 1].Span.End, 0);
            Report(DiagnosticDescriptors.ExpectedEvaluationCondition, afterPrevious, TokenFacts.Describe(Current));
        }

        // '?' introduces the logic: statements separated by commas.
        Token? question = null;
        var statements = ImmutableArray.CreateBuilder<StatementSyntax>();
        var statementSeparators = ImmutableArray.CreateBuilder<Token>();
        if (Current.Kind == TokenKind.Question)
        {
            question = NextToken();
            statements.Add(ParseWithin(CommaUse.Statements, ParseStatement));
            while (Current.Kind == TokenKind.Comma)
            {
                statementSeparators.Add(NextToken());
                statements.Add(ParseWithin(CommaUse.Statements, ParseStatement));
            }
        }

        var period = MatchTerminator(question is null ? DiagnosticDescriptors.ExpectedQualification : null);
        return new OperationDeclarationSyntax(
            nameWords, parent, doubleColon, description, colon, operationKeyword, parameters,
            qualifications.ToImmutable(), qualificationSeparators.ToImmutable(), question,
            statements.ToImmutable(), statementSeparators.ToImmutable(), period);
    }

    /// <summary>G-OP-2: <c>&lt; name { , name } &gt;</c>.</summary>
    private ParameterListSyntax ParseParameters()
    {
        var lessThan = NextToken();
        var names = ImmutableArray.CreateBuilder<NameSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        names.Add(ParseName(DiagnosticDescriptors.ExpectedName));
        while (Current.Kind == TokenKind.Comma)
        {
            separators.Add(NextToken());
            names.Add(ParseName(DiagnosticDescriptors.ExpectedName));
        }

        var greaterThan = Match(TokenKind.GreaterThan);
        return new ParameterListSyntax(lessThan, names.ToImmutable(), separators.ToImmutable(), greaterThan);
    }

    private bool AtQualification() => Current.Kind == TokenKind.WhenKeyword || AtOrder() || AtDependence() || AtDefault() || AtVerify();

    private bool AtOrder() => AtLaterKeyword("before", TokenKind.BeforeKeyword) || AtLaterKeyword("after", TokenKind.AfterKeyword);

    private bool AtDependence() => AtLaterKeyword("with", TokenKind.WithKeyword) || AtLaterKeyword("without", TokenKind.WithoutKeyword);

    private bool AtDefault() => AtLaterKeyword("default", TokenKind.DefaultKeyword);

    private bool AtVerify() => AtLaterKeyword("verify", TokenKind.VerifyKeyword);

    /// <summary>
    /// G-OP-3, G-OP-4: <c>when initialized</c>, or <c>when value</c>. G-OP-5: <c>before</c> or
    /// <c>after</c>, and <c>all</c> or a name. G-OP-6: <c>with</c> or <c>without</c>, and a name. G-OP-8: <c>default</c>.
    /// G-RULE-2: <c>verify value</c>.
    /// </summary>
    private QualificationSyntax ParseQualification()
    {
        if (AtOrder())
        {
            var keyword = NextToken();
            return Current.Kind == TokenKind.AllKeyword
                ? new OrderSyntax(keyword, NextToken(), null)
                : new OrderSyntax(keyword, null, ParseOperationName());
        }

        if (AtDependence())
        {
            return new DependenceSyntax(NextToken(), ParseOperationName());
        }

        if (AtDefault())
        {
            return new DefaultSyntax(null, NextToken());
        }

        if (AtVerify())
        {
            return new VerifySyntax(NextToken(), ParseWithin(CommaUse.Qualifications, ParseExpression));
        }

        var when = Current.Kind == TokenKind.WhenKeyword
            ? NextToken()
            : Missing(TokenKind.WhenKeyword, DiagnosticDescriptors.ExpectedQualification);
        if (Current.Kind == TokenKind.InitializedKeyword)
        {
            return new WhenInitializedSyntax(when, NextToken());
        }

        if (Current.Kind == TokenKind.DefaultKeyword)
        {
            Report(DiagnosticDescriptors.DefaultAfterWhen, Current.Span);
            return new DefaultSyntax(when, NextToken());
        }

        if (Current.Kind != TokenKind.NotKeyword && !AtValueStart())
        {
            return new WhenInitializedSyntax(when, Missing(TokenKind.InitializedKeyword, DiagnosticDescriptors.ExpectedInitialized));
        }

        var value = ParseWithin(CommaUse.Qualifications, ParseExpression);
        if (Current.Kind == TokenKind.IsKeyword)
        {
            // 'is' doesn't compare.
            Report(DiagnosticDescriptors.NotACondition, Current.Span, TokenFacts.GetDisplayName(TokenKind.IsKeyword));
            var end = Current.FullSpan.Start;
            SkipTokensUntil(() => Current.Kind is TokenKind.Comma or TokenKind.Question or TokenKind.Period or TokenKind.EndOfFile || AtDeclarationStart());
            value = new ComparisonExpressionSyntax(
                value, new Token(TokenKind.EqualsSign, new TextSpan(end, 0), string.Empty, IsMissing: true), new MissingExpressionSyntax(end));
        }

        return new WhenConditionSyntax(when, value);
    }

    /// <summary>The name of another operation. The name of the next declaration isn't one, so then it is missing.</summary>
    private NameSyntax ParseOperationName() => AtDeclarationStart()
        ? new NameSyntax([Missing(TokenKind.Word, DiagnosticDescriptors.ExpectedName)])
        : ParseName(DiagnosticDescriptors.ExpectedName);

    /// <summary>Whether a value can start here.</summary>
    private bool AtValueStart() => Current.Kind
        is TokenKind.String or TokenKind.StringStart or TokenKind.Number or TokenKind.ItselfKeyword or TokenKind.Minus or TokenKind.OpenParenthesis
            or TokenKind.TrueKeyword or TokenKind.FalseKeyword or TokenKind.ThisKeyword
        || (Current.Kind == TokenKind.Word && !AtDeclarationStart());

    /// <summary>
    /// A statement of operation logic: <c>evaluate value</c> (G-EVAL-1), <c>target is value</c> (G-IS-1, G-IS-2), or both in
    /// one: <c>evaluate name is value</c> (G-IS-2).
    /// </summary>
    private StatementSyntax ParseStatement()
    {
        if (Current.Kind != TokenKind.EvaluateKeyword && FindIs() is { } isPosition)
        {
            return ParseChange(isPosition);
        }

        var evaluate = Current.Kind == TokenKind.EvaluateKeyword
            ? NextToken()
            : Missing(TokenKind.EvaluateKeyword, DiagnosticDescriptors.ExpectedStatement);
        if (!evaluate.IsMissing && FindIs(isAfterEvaluate: true) is { } nameEnd)
        {
            return new EvaluateNamedStatementSyntax(evaluate, ParseChange(nameEnd));
        }

        return new EvaluateStatementSyntax(evaluate, Current.Kind == TokenKind.LessThan ? ParseWithin(CommaUse.Values, ParseOperable) : ParseExpression());
    }

    /// <summary>
    /// Where this statement's <c>is</c> is, if it has one after something else. It then can't be any other statement, whatever
    /// is wrong with the rest. In a program of an older version <c>is</c> is a word, which becomes the keyword here so that
    /// the binder can say which version it needs. Only after <c>evaluate</c> can it really be part of a name, unless no name
    /// could be followed by what comes next.
    /// </summary>
    private int? FindIs(bool isAfterEvaluate = false)
    {
        var open = 0;
        for (var position = _position; position < _tokens.Length; position++)
        {
            var token = _tokens[position];
            switch (token.Kind)
            {
                case TokenKind.OpenParenthesis or TokenKind.OpenBracket or TokenKind.OpenBrace or TokenKind.StringStart:
                    open++;
                    break;

                case TokenKind.CloseParenthesis or TokenKind.CloseBracket or TokenKind.CloseBrace or TokenKind.StringEnd:
                    open--;
                    break;

                case TokenKind.Comma when open <= 0:
                case TokenKind.Period or TokenKind.DoubleColon or TokenKind.EvaluateKeyword or TokenKind.EndOfFile:
                    return null;

                case TokenKind.IsKeyword when open <= 0 && position > _position:
                    return position;

                case TokenKind.Word when token.Text == "is" && open <= 0 && position > _position
                    && (!isAfterEvaluate || _tokens[position + 1].Kind is TokenKind.String or TokenKind.StringStart or TokenKind.Number):
                    _tokens[position] = token with { Kind = TokenKind.IsKeyword };
                    return position;
            }
        }

        return null;
    }

    /// <summary>
    /// G-IS-1: <c>target is value</c>, where the target is a name with any details, the last of which can be several:
    /// <c>name { ( name ) } [ ( name , name { , name } ) ] is ( value | { value { , value } } )</c>.
    /// </summary>
    private ChangeStatementSyntax ParseChange(int isPosition)
    {
        ExpressionSyntax target;
        if (Current.Kind == TokenKind.Word)
        {
            target = new InputExpressionSyntax(ParseName(DiagnosticDescriptors.ExpectedName));
            while (Current.Kind == TokenKind.OpenParenthesis && target is not DetailsExpressionSyntax && !IsTooDeep(target))
            {
                target = ParseDetails(target, canBeSeveral: true);
            }
        }
        else
        {
            target = new MissingExpressionSyntax(Current.FullSpan.Start);
        }

        if (_position < isPosition)
        {
            Report(DiagnosticDescriptors.ExpectedTarget, TextSpan.FromBounds(Current.Span.Start, _tokens[isPosition - 1].Span.End));
            SkipTokensUntil(() => _position >= isPosition);
        }

        var isKeyword = Match(TokenKind.IsKeyword);
        return new ChangeStatementSyntax(target, isKeyword, Current.Kind == TokenKind.OpenBrace ? ParseWithin(CommaUse.Values, ParseValues) : ParseExpression());
    }

    /// <summary>
    /// G-VAL-6: <c>( name )</c>, or G-IS-1: <c>( name { , name } )</c>. Several names are read in any case, so that it is one
    /// mistake where they can't be.
    /// </summary>
    private ExpressionSyntax ParseDetails(ExpressionSyntax value, bool canBeSeveral)
    {
        var open = NextToken();
        var names = ImmutableArray.CreateBuilder<NameSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        names.Add(ParseDetailName());
        if (!canBeSeveral && Current.Kind == TokenKind.Comma)
        {
            Missing(TokenKind.CloseParenthesis, DiagnosticDescriptors.ExpectedToken, TokenFacts.GetDisplayName(TokenKind.CloseParenthesis));
        }

        while (Current.Kind == TokenKind.Comma)
        {
            separators.Add(NextToken());
            names.Add(ParseDetailName());
        }

        var close = Match(TokenKind.CloseParenthesis);
        return names.Count == 1
            ? new DetailExpressionSyntax(value, open, names[0], close)
            : new DetailsExpressionSyntax(value, open, names.ToImmutable(), separators.ToImmutable(), close);
    }

    /// <summary>The name of a detail. <c>itself</c> is read as one too, and the binder then says why it can't be.</summary>
    private NameSyntax ParseDetailName() =>
        Current.Kind == TokenKind.ItselfKeyword ? new NameSyntax([NextToken()]) : ParseName(DiagnosticDescriptors.ExpectedName);

    /// <summary>G-IS-1: <c>{ value { , value } }</c></summary>
    private ValuesExpressionSyntax ParseValues()
    {
        var open = NextToken();
        var values = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        values.Add(ParseExpression());
        while (Current.Kind == TokenKind.Comma)
        {
            separators.Add(NextToken());
            values.Add(ParseExpression());
        }

        return new ValuesExpressionSyntax(open, values.ToImmutable(), separators.ToImmutable(), Match(TokenKind.CloseBrace));
    }

    /// <summary>G-VAL-3: <c>&lt; value { , value } &gt;</c>, contexts evaluated together. <c>&gt;</c> can't compare here.</summary>
    private OperableExpressionSyntax ParseOperable()
    {
        var lessThan = NextToken();
        var contexts = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        contexts.Add(ParseSum());
        while (Current.Kind == TokenKind.Comma)
        {
            separators.Add(NextToken());
            contexts.Add(ParseSum());
        }

        var greaterThan = Match(TokenKind.GreaterThan);
        return new OperableExpressionSyntax(lessThan, contexts.ToImmutable(), separators.ToImmutable(), greaterThan);
    }

    // G-VAL-10, G-VAL-7: the operators, from the one that applies last to the one that applies first.

    /// <summary>Any value: <c>both { || both }</c></summary>
    private ExpressionSyntax ParseExpression()
    {
        var left = ParseBoth();
        while (Current.Kind == TokenKind.BarBar && !IsTooDeep(left))
        {
            left = ParseLogicRight(left, ParseBoth);
        }

        return left;
    }

    /// <summary><c>test { &amp;&amp; test }</c></summary>
    private ExpressionSyntax ParseBoth()
    {
        var left = ParseTest();
        while (Current.Kind == TokenKind.AmpersandAmpersand && !IsTooDeep(left))
        {
            left = ParseLogicRight(left, ParseTest);
        }

        return left;
    }

    private LogicExpressionSyntax ParseLogicRight(ExpressionSyntax left, Func<ExpressionSyntax> parse)
    {
        var operatorToken = NextToken();
        var right = parse();
        IsTooDeep(right);
        return new LogicExpressionSyntax(left, operatorToken, right);
    }

    /// <summary><c>[ not ] sum [ comparison sum | phrase ]</c></summary>
    private ExpressionSyntax ParseTest()
    {
        if (Current.Kind == TokenKind.NotKeyword)
        {
            var not = NextToken();
            var value = ParseQuestionOrComparison();
            IsTooDeep(value);
            return new NotExpressionSyntax(not, value);
        }

        return ParseQuestionOrComparison();
    }

    private ExpressionSyntax ParseQuestionOrComparison()
    {
        var value = ParseComparison(ParseQualifierUse());
        var isQuestion = Current.Kind == TokenKind.IsKeyword ? TokenFacts.IsAnyWord(Peek(1))
            : Current.Kind == TokenKind.Word && value is ThisExpressionSyntax or DetailExpressionSyntax or ParenthesizedExpressionSyntax
                && !LineBreakBetween(_tokens[_position - 1], Current);
        if (!isQuestion || !LanguageFeatures.IsAvailable(LanguageFeature.Qualifiers, _languageVersion)
            || IsTooDeep(value))
        {
            return value;
        }

        // These words can only be meant as a qualifier.
        var words = _tokens.AsSpan(_position, NextStop(_position) - _position).ToImmutableArray();
        _position += words.Length;
        _hasFailed = true;
        return new UnknownQualifierSyntax(value, words);
    }

    /// <summary>
    /// G-QUAL-2: a value and the phrase of a qualifier, if what follows can be read as that. If it can be read in several ways, they
    /// are all in the result, for the binder to choose from. Null if it is a value by itself.
    /// </summary>
    private ExpressionSyntax? ParseQualifierUse()
    {
        if (_phrases.IsEmpty)
        {
            return null;
        }

        var start = _position;
        var stop = NextStop(start);
        var readings = new List<(int End, ExpressionSyntax Value)>();
        foreach (var wordPosition in OuterPositions(start, stop).Where(p => p > start))
        {
            foreach (var phrase in _phrases.StartingWith(_tokens[wordPosition].Text))
            {
                var uses = MatchPhrase(phrase, 0, wordPosition, [], []).Take(MaxReadings - readings.Count).ToList();
                if (uses.Count > 0 && TryParseSum(start, wordPosition) is { } value && value.Depth < MaxValueDepth)
                {
                    readings.AddRange(uses.Select(use => (use.End, (ExpressionSyntax)new QualifierUseSyntax(
                        value, phrase, use.Arguments, _tokens.AsSpan(wordPosition, use.End - wordPosition).ToImmutableArray()))));
                }
            }
        }

        // The same words can be a name.
        var name = TryParseSum(start, stop);
        if (readings.Count == 0)
        {
            return name is null ? ParseIncompleteUse(start, stop) : null;
        }

        if (name is not null)
        {
            if (TokenFacts.IsComparison(Peek(stop - start).Kind))
            {
                return null;
            }

            readings.Add((stop, name));
        }

        // A comma can belong to the phrase or come after it (G-QUAL-3).
        var end = readings.Max(r => r.End);
        var longest = readings.Find(r => r.End == end).Value as QualifierUseSyntax;
        if (readings.Exists(r => r.End < end && CanGoOnAfter(r.End)) || (_commaUse == CommaUse.Values && longest?.Phrase.Parts.Any(p => p.Text == ",") == true))
        {
            Report(DiagnosticDescriptors.AmbiguousComma, TextSpan.FromBounds(Current.Span.Start, _tokens[end - 1].Span.End), longest?.Phrase.Text);
        }

        if (TokenFacts.IsComparison(Peek(end - start).Kind))
        {
            Report(DiagnosticDescriptors.ComparedQualifier, TextSpan.FromBounds(Current.Span.Start, _tokens[end - 1].Span.End), _tokens[end].Text);
        }

        _position = end;
        var chosen = readings.Where(r => r.End == end).Select(r => r.Value).ToImmutableArray();
        return chosen.Length == 1 ? chosen[0] : new AmbiguousExpressionSyntax(chosen);
    }

    /// <summary>A value and the beginning of a phrase that has values, if the rest of it doesn't follow. Such words can't be anything else.</summary>
    private UnknownQualifierSyntax? ParseIncompleteUse(int start, int stop)
    {
        foreach (var wordPosition in OuterPositions(start, stop).Where(p => p > start))
        {
            if (_phrases.StartingWith(_tokens[wordPosition].Text).Any(p => p.Parts.Any(part => part.IsType)) && TryParseSum(start, wordPosition) is { } value && value.Depth < MaxValueDepth)
            {
                _hasFailed = true;
                _position = stop;
                return new UnknownQualifierSyntax(value, _tokens.AsSpan(wordPosition, stop - wordPosition).ToImmutableArray());
            }
        }

        return null;
    }

    /// <summary>
    /// G-QUAL-3: the ways to read the rest of a phrase, from its part <paramref name="index"/> on, at <paramref name="position"/>: where each
    /// ends, and the values in it. What was tried without finding any is in <paramref name="failed"/>, so that it isn't tried again.
    /// </summary>
    private IEnumerable<(int End, ImmutableArray<ExpressionSyntax> Arguments)> MatchPhrase(
        QualifierPhrase phrase, int index, int position, ImmutableArray<ExpressionSyntax> arguments, HashSet<(int Index, int Position)> failed)
    {
        // Words and commas have one place where they can be.
        for (; index < phrase.Parts.Length && !phrase.Parts[index].IsType; index++, position++)
        {
            if (position >= _end || _tokens[position].Text != phrase.Parts[index].Text)
            {
                yield break;
            }
        }

        if (index == phrase.Parts.Length)
        {
            if (IsStop(position))
            {
                yield return (position, arguments);
            }

            yield break;
        }

        if (position >= _end || failed.Contains((index, position)))
        {
            yield break;
        }

        // A value goes up to the next word of the phrase, which may also be a word of the value, or else as far as a value can.
        var isLast = index == phrase.Parts.Length - 1;
        var stop = NextStop(position);
        var found = false;
        foreach (var end in isLast ? [stop] : OuterPositions(position, stop).Append(stop).Where(p => p > position && p < _end && _tokens[p].Text == phrase.Parts[index + 1].Text))
        {
            if (TryParseSum(position, end) is not { } value || value.Depth >= MaxValueDepth)
            {
                continue;
            }

            foreach (var reading in MatchPhrase(phrase, index + 1, end, arguments.Add(value), failed))
            {
                found = true;
                yield return reading;
            }
        }

        if (!found)
        {
            failed.Add((index, position));
        }
    }

    /// <summary>The value from <paramref name="start"/> up to <paramref name="end"/>, if these tokens are exactly that.</summary>
    private ExpressionSyntax? TryParseSum(int start, int end)
    {
        if (_triedSums.TryGetValue((start, end), out var tried))
        {
            return tried;
        }

        var parser = new Parser(this, start, end);
        var value = parser.ParseSum();
        return _triedSums[(start, end)] = parser._hasFailed || parser._position != end ? null : value;
    }

    /// <summary>Whether a comma at <paramref name="position"/> can separate qualifications or statements, going by what comes after it.</summary>
    private bool CanGoOnAfter(int position)
    {
        var outer = _position;
        _position = position + 1;
        var result = _commaUse switch
        {
            CommaUse.Qualifications => AtQualification(),
            CommaUse.Statements => Current.Kind == TokenKind.EvaluateKeyword || FindIs() is not null,
            _ => false,
        };
        _position = outer;
        return result;
    }

    /// <summary>The first position from <paramref name="position"/> on, outside of any brackets, where a value without '&amp;&amp;' and such must end.</summary>
    private int NextStop(int position)
    {
        foreach (var outer in OuterPositions(position, _end))
        {
            if (IsStop(outer))
            {
                return outer;
            }
        }

        return _end;
    }

    /// <summary>The positions outside of any brackets that open after <paramref name="start"/>. What closes one that opened before it is included.</summary>
    private IEnumerable<int> OuterPositions(int start, int end)
    {
        var open = 0;
        for (var position = start; position < end; position++)
        {
            switch (_tokens[position].Kind)
            {
                case TokenKind.OpenParenthesis or TokenKind.OpenBracket or TokenKind.OpenBrace or TokenKind.StringStart:
                    open++;
                    break;

                case TokenKind.CloseParenthesis or TokenKind.CloseBracket or TokenKind.CloseBrace or TokenKind.StringEnd when open > 0:
                    open--;
                    break;

                // A sentence ends here even if a bracket is still open.
                case TokenKind.Period or TokenKind.DoubleColon:
                    yield return position;
                    break;

                default:
                    if (open == 0)
                    {
                        yield return position;
                    }

                    break;
            }
        }
    }

    private bool IsStop(int position)
    {
        if (position >= _end)
        {
            return true;
        }

        switch (_tokens[position].Kind)
        {
            case TokenKind.Comma or TokenKind.Period or TokenKind.Question or TokenKind.Colon or TokenKind.DoubleColon or TokenKind.Semicolon or TokenKind.Arrow
                or TokenKind.AmpersandAmpersand or TokenKind.BarBar
                or TokenKind.CloseParenthesis or TokenKind.CloseBracket or TokenKind.CloseBrace or TokenKind.StringMiddle or TokenKind.StringEnd or TokenKind.EvaluateKeyword or TokenKind.EndOfFile:
                return true;

            // The name of a declaration is a line of its own, or the '.' before it is missing.
            case TokenKind.Word when position > _position && (_tokens[position - 1].Kind != TokenKind.Word || LineBreakBetween(_tokens[position - 1], _tokens[position])):
                var (outer, known) = (_position, _noDeclarationBefore);
                (_position, _noDeclarationBefore) = (position, 0);
                var result = AtDeclarationStart();
                (_position, _noDeclarationBefore) = (outer, known);
                return result;

            default:
                return TokenFacts.IsComparison(_tokens[position].Kind);
        }
    }

    /// <summary>A comparison, if one follows. <paramref name="first"/> is its left side if that was already read.</summary>
    private ExpressionSyntax ParseComparison(ExpressionSyntax? first)
    {
        var left = first ?? ParseSum();
        var isReported = !LanguageFeatures.IsAvailable(LanguageFeature.Conditions, _languageVersion); // the binder reports it then
        while (TokenFacts.IsComparison(Current.Kind) && !IsTooDeep(left))
        {
            if (left is ComparisonExpressionSyntax && !isReported)
            {
                Report(DiagnosticDescriptors.ChainedComparison, Current.Span,
                    LanguageFeatures.IsAvailable(LanguageFeature.Logic, _languageVersion) ? "0 < count && count < 5" : "when 0 < count, when count < 5");
                isReported = true;
            }

            var comparison = NextToken();
            var right = ParseSum();
            IsTooDeep(right);
            left = new ComparisonExpressionSyntax(left, comparison, right);
        }

        return left;
    }

    /// <summary><c>product { ( + | - ) product }</c></summary>
    private ExpressionSyntax ParseSum()
    {
        var left = ParseProduct();
        while (Current.Kind is TokenKind.Plus or TokenKind.Minus && !IsTooDeep(left))
        {
            left = ParseRight(left, ParseProduct);
        }

        return left;
    }

    /// <summary><c>converted { ( * | / | % ) converted }</c></summary>
    private ExpressionSyntax ParseProduct()
    {
        var left = ParseConverted();
        while (Current.Kind is TokenKind.Asterisk or TokenKind.Slash or TokenKind.Percent && !IsTooDeep(left))
        {
            left = ParseRight(left, ParseConverted);
        }

        return left;
    }

    private BinaryExpressionSyntax ParseRight(ExpressionSyntax left, Func<ExpressionSyntax> parse)
    {
        var operatorToken = NextToken();
        var right = parse();
        IsTooDeep(right);
        return new BinaryExpressionSyntax(left, operatorToken, right);
    }

    /// <summary>G-VAL-2, G-VAL-8: <c>signed { ( as | to ) Type Name }</c></summary>
    private ExpressionSyntax ParseConverted()
    {
        var value = ParseSigned();
        while ((Current.Kind == TokenKind.AsKeyword || AtLaterKeyword("to", TokenKind.ToKeyword)) && !IsTooDeep(value))
        {
            var keyword = NextToken();
            var target = ParseName(DiagnosticDescriptors.ExpectedName);
            value = keyword.Kind == TokenKind.AsKeyword
                ? new AsExpressionSyntax(value, keyword, target)
                : new ToExpressionSyntax(value, keyword, target);
        }

        return value;
    }

    /// <summary>
    /// Whether the current token is a keyword that came after the first language version. In a program of an older version
    /// it is a word, and a word where only the keyword can be must be meant as one. Taking it as the keyword lets the binder
    /// say which version it needs.
    /// </summary>
    private bool AtLaterKeyword(string text, TokenKind kind)
    {
        if (Current.Kind == TokenKind.Word && Current.Text == text && !AtDeclarationStart())
        {
            _tokens[_position] = Current with { Kind = kind };
        }

        return Current.Kind == kind;
    }

    /// <summary><c>[ - ] detailed</c></summary>
    private ExpressionSyntax ParseSigned()
    {
        if (Current.Kind != TokenKind.Minus)
        {
            return ParseDetailed();
        }

        var minus = NextToken();
        var value = ParseDetailed();
        IsTooDeep(value);
        return new NegativeExpressionSyntax(minus, value);
    }

    /// <summary>G-VAL-6: <c>basic { ( name ) }</c>, a value followed by any details.</summary>
    private ExpressionSyntax ParseDetailed()
    {
        var value = ParseBasicValue();
        while (Current.Kind == TokenKind.OpenParenthesis && !IsTooDeep(value))
        {
            value = ParseDetails(value, canBeSeveral: false);
        }

        return value;
    }

    /// <summary>G-VAL-1, G-VAL-4: a literal, the name of an input context, or a value in parentheses.</summary>
    private ExpressionSyntax ParseBasicValue()
    {
        switch (Current.Kind)
        {
            case TokenKind.String:
                return new StringLiteralSyntax(NextToken());

            case TokenKind.ItselfKeyword:
                return new ItselfExpressionSyntax(NextToken());

            case TokenKind.ThisKeyword:
                return new ThisExpressionSyntax(NextToken());

            case TokenKind.StringStart when _openGroups < MaxValueDepth:
                return ParseText();

            case TokenKind.Number:
                return new NumberLiteralSyntax(NextToken());

            case TokenKind.TrueKeyword or TokenKind.FalseKeyword:
                return new BoolLiteralSyntax(NextToken());

            // The next declaration's name isn't a value: the value and the period before it are missing.
            case TokenKind.Word when !AtDeclarationStart():
                var input = new InputExpressionSyntax(ParseName(DiagnosticDescriptors.ExpectedName));
                return Current.Kind == TokenKind.OpenBracket ? ParseWithin(CommaUse.Values, () => ParseInstance(input)) : input;

            case TokenKind.OpenParenthesis when _openGroups < MaxValueDepth:
                var open = NextToken();
                _openGroups++;
                var value = ParseWithin(CommaUse.Nothing, ParseExpression);
                _openGroups--;
                IsTooDeep(value);
                return new ParenthesizedExpressionSyntax(open, value, Match(TokenKind.CloseParenthesis));

            case TokenKind.OpenParenthesis or TokenKind.StringStart:
                ReportTooDeep();
                return new MissingExpressionSyntax(Current.FullSpan.Start);

            default:
                return MissingValue();
        }
    }

    /// <summary>G-VAL-5: <c>Type [ [ given { , given } ] ]</c>, where a given is <c>value</c> or <c>name [ value ]</c>.</summary>
    private ExpressionSyntax ParseInstance(InputExpressionSyntax name)
    {
        if (_openGroups >= MaxValueDepth)
        {
            ReportTooDeep();
            return name;
        }

        var open = NextToken();
        var values = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        var separators = ImmutableArray.CreateBuilder<Token>();
        _openGroups++;
        if (Current.Kind != TokenKind.CloseBracket)
        {
            values.Add(ParseExpression());
            while (Current.Kind == TokenKind.Comma)
            {
                separators.Add(NextToken());
                values.Add(ParseExpression());
            }
        }

        _openGroups--;
        foreach (var value in values)
        {
            IsTooDeep(value);
        }

        return new InstanceExpressionSyntax(name, open, values.ToImmutable(), separators.ToImmutable(), Match(TokenKind.CloseBracket));
    }

    /// <summary>G-LEX-5: a string with values in it. The lexer gives each one an end, even when the source doesn't.</summary>
    private TextExpressionSyntax ParseText()
    {
        var pieces = ImmutableArray.CreateBuilder<Token>();
        var values = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        pieces.Add(NextToken());
        var end = EndOfString(_position);
        if (TokenFacts.IsUnclosedString(_tokens[end]))
        {
            _unclosedStringEnd = Math.Max(_unclosedStringEnd, end);
        }

        do
        {
            _openGroups++;
            var value = ParseWithin(CommaUse.Nothing, ParseExpression);
            _openGroups--;
            IsTooDeep(value);
            values.Add(value);

            // Anything else before the ')' is one mistake. There is no next piece if a value that is too deep was skipped.
            var next = NextPieceOfString(_position);
            if (_tokens[next].Kind != TokenKind.EndOfFile && (next != _position || _tokens[next].Text == "\""))
            {
                Missing(TokenKind.CloseParenthesis, DiagnosticDescriptors.ExpectedToken, TokenFacts.GetDisplayName(TokenKind.CloseParenthesis));
                SkipTokensUntil(() => _position >= next || Current.Kind == TokenKind.EndOfFile);
            }

            pieces.Add(Current.Kind is TokenKind.StringMiddle or TokenKind.StringEnd
                ? NextToken()
                : new Token(TokenKind.StringEnd, new TextSpan(Current.FullSpan.Start, 0), string.Empty, IsMissing: true));
        }
        while (pieces[^1].Kind == TokenKind.StringMiddle);

        return new TextExpressionSyntax(pieces.ToImmutable(), values.ToImmutable());
    }

    /// <summary>Where the string goes on whose value <paramref name="position"/> is in, past any strings in that value.</summary>
    private int NextPieceOfString(int position)
    {
        var open = 0;
        while (position < _tokens.Length - 1 && (open > 0 || _tokens[position].Kind is not TokenKind.StringMiddle and not TokenKind.StringEnd))
        {
            open += _tokens[position].Kind switch
            {
                TokenKind.StringStart => 1,
                TokenKind.StringEnd => -1,
                _ => 0,
            };
            position++;
        }

        return position;
    }

    /// <summary>Where the string ends whose value <paramref name="position"/> is in.</summary>
    private int EndOfString(int position)
    {
        position = NextPieceOfString(position);
        while (_tokens[position].Kind == TokenKind.StringMiddle)
        {
            position = NextPieceOfString(position + 1);
        }

        return position;
    }

    /// <summary>Whether <paramref name="value"/> can't become part of another one, reporting it if so.</summary>
    private bool IsTooDeep(ExpressionSyntax value)
    {
        if (value.Depth < MaxValueDepth)
        {
            return false;
        }

        ReportTooDeep();
        return true;
    }

    /// <summary>Reports a value that is nested too deeply, and skips the rest of it without further errors.</summary>
    private void ReportTooDeep()
    {
        Report(DiagnosticDescriptors.ValueTooDeep, Current.Span, MaxValueDepth);
        SkipTokensUntil(() => Current.Kind is TokenKind.Period or TokenKind.EndOfFile || AtDeclarationStart());
        _lastErrorPosition = Current.Span.Start;
    }

    private MissingExpressionSyntax MissingValue()
    {
        Report(DiagnosticDescriptors.ExpectedValue, Current.Span, TokenFacts.Describe(Current));
        return new MissingExpressionSyntax(Current.FullSpan.Start);
    }
}
