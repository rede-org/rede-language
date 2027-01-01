using System.Collections.Immutable;
using Rede.Language.Analysis;
using Rede.Language.Diagnostics;
using Rede.Language.Semantics;
using Rede.Language.Text;

namespace Rede.Language.Lexing;

/// <summary>
/// Turns source text into tokens, following .dev/Language/Glossary.md and the G-LEX rules in Grammar.md.
/// Whitespace, line breaks and comments (G-LEX-1) become trivia on the tokens, so concatenating every
/// token's full text reproduces the source exactly.
/// </summary>
/// <remarks>
/// <para>
/// The lexer has two mode switches. After a <c>::</c> it is inside a declaration's description (G-DATA-2):
/// free prose up to the next <c>:</c>. There, letters/digits/'_' runs become
/// <see cref="TokenKind.DescriptionWord"/> and every other character becomes a
/// <see cref="TokenKind.DescriptionSymbol"/>, so prose may contain any punctuation (periods, commas, quotes)
/// without errors. Comments still work inside a description.
/// </para>
/// <para>
/// Never throws on bad input: unexpected characters become <see cref="TokenKind.Bad"/> tokens plus a
/// diagnostic. The token stream always ends with exactly one <see cref="TokenKind.EndOfFile"/> token.
/// </para>
/// </remarks>
internal sealed class Lexer
{
    /// <summary>The comment delimiter (glossary: backtick; grammar: G-LEX-1).</summary>
    internal const char CommentDelimiter = '`';

    /// <summary>Some editors begin a file with this. It is ignored there (G-LEX-1) and an error anywhere else.</summary>
    private const char ByteOrderMark = '\uFEFF';

    private readonly SourceText _source;
    private readonly LanguageVersion _languageVersion;
    private readonly DiagnosticBag _diagnostics;
    private int _position;
    private bool _inDescription;
    private bool _atDescriptionStart;

    /// <summary>
    /// The strings whose value is being read (G-LEX-5), innermost last: where each one starts, and how many parentheses are
    /// open in the value.
    /// </summary>
    private readonly Stack<(int Start, int OpenParentheses)> _strings = new();

    /// <summary>Whether one of <see cref="_strings"/> was already reported as unclosed. The rest are the same mistake.</summary>
    private bool _reportedUnclosed;

    private Lexer(SourceText source, LanguageVersion languageVersion, DiagnosticBag diagnostics)
    {
        _source = source;
        _languageVersion = languageVersion;
        _diagnostics = diagnostics;
    }

    /// <summary>Lexes a document written in <paramref name="languageVersion"/>, which decides what is a keyword (G-LEX-2).</summary>
    public static ImmutableArray<Token> Lex(SourceText source, LanguageVersion languageVersion, DiagnosticBag diagnostics)
    {
        var lexer = new Lexer(source, languageVersion, diagnostics);
        var tokens = ImmutableArray.CreateBuilder<Token>();
        Token token;
        do
        {
            token = lexer.NextToken();
            tokens.Add(token);
        }
        while (token.Kind != TokenKind.EndOfFile);

        return tokens.ToImmutable();
    }

    private char Current => Peek(0);

    private char Peek(int offset)
    {
        var index = _position + offset;
        return index < _source.Length ? _source[index] : '\0';
    }

    private bool AtEnd => _position >= _source.Length;

    private static bool IsWordStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private Token NextToken()
    {
        var leading = ReadTrivia(trailing: false);
        var token = _inDescription ? LexDescriptionToken() : LexToken();
        if (token.Kind == TokenKind.EndOfFile)
        {
            return token with { LeadingTrivia = leading };
        }

        if (token.Kind == TokenKind.DoubleColon)
        {
            _inDescription = true;
            _atDescriptionStart = true;
        }

        var trailing = ReadTrivia(trailing: true);
        return token with { LeadingTrivia = leading, TrailingTrivia = trailing };
    }

    private Token LexToken()
    {
        var start = _position;
        if (_strings.Count > 0 && LexInString() is { } token)
        {
            return token;
        }

        if (AtEnd)
        {
            return new Token(TokenKind.EndOfFile, new TextSpan(start, 0), string.Empty);
        }

        switch (Current)
        {
            case ':' when Peek(1) == ':' && _strings.Count == 0: return Fixed(TokenKind.DoubleColon, 2);
            case ':': return Fixed(TokenKind.Colon, 1);
            case ',': return Fixed(TokenKind.Comma, 1);
            case '.': return Fixed(TokenKind.Period, 1); // a period between digits was consumed by LexNumber
            case '[': return Fixed(TokenKind.OpenBracket, 1);
            case ']': return Fixed(TokenKind.CloseBracket, 1);
            case '{': return Fixed(TokenKind.OpenBrace, 1);
            case '}': return Fixed(TokenKind.CloseBrace, 1);
            case '(': return Fixed(TokenKind.OpenParenthesis, 1);
            case ')': return Fixed(TokenKind.CloseParenthesis, 1);
            case '+': return Fixed(TokenKind.Plus, 1);
            case '-': return Fixed(TokenKind.Minus, 1);
            case '*': return Fixed(TokenKind.Asterisk, 1);
            case '/': return Fixed(TokenKind.Slash, 1);
            case '%': return Fixed(TokenKind.Percent, 1);
            case '?': return Fixed(TokenKind.Question, 1);
            case ';': return Fixed(TokenKind.Semicolon, 1);
            case '=' when Peek(1) == '>': return Fixed(TokenKind.Arrow, 2);
            case '=': return Fixed(TokenKind.EqualsSign, 1);
            case '&' when Peek(1) == '&': return Fixed(TokenKind.AmpersandAmpersand, 2);
            case '|' when Peek(1) == '|': return Fixed(TokenKind.BarBar, 2);
            case '<' when Peek(1) == '=': return Fixed(TokenKind.LessThanOrEqual, 2);
            case '>' when Peek(1) == '=': return Fixed(TokenKind.GreaterThanOrEqual, 2);
            case '<': return Fixed(TokenKind.LessThan, 1);
            case '>': return Fixed(TokenKind.GreaterThan, 1);
            case '"': return LexString(TokenKind.String, start);
        }

        if (char.IsAsciiDigit(Current))
        {
            return LexNumber();
        }

        if (IsWordStart(Current))
        {
            return LexWordOrKeyword();
        }

        // Unexpected character (consume a whole surrogate pair so the diagnostic shows the real character).
        _position += CharacterLength();
        var span = TextSpan.FromBounds(start, _position);
        var text = _source.ToString(span);
        _diagnostics.Report(DiagnosticDescriptors.UnexpectedCharacter, new SourceLocation(_source, span), text);
        return new Token(TokenKind.Bad, span, text);
    }

    /// <summary>
    /// G-DATA-2: inside a description, the first ':' ends it (always a single colon). Everything else is
    /// prose: word runs, or single other characters. Trivia (whitespace, comments) is read as usual.
    /// </summary>
    private Token LexDescriptionToken()
    {
        var start = _position;
        if (AtEnd)
        {
            return new Token(TokenKind.EndOfFile, new TextSpan(start, 0), string.Empty);
        }

        // G-DATA-1, G-OP-1: a declaration whose first word after '::' is 'context', 'record' or 'operation'
        // has no description (e.g. "Output Hello World :: operation when initialized? …").
        if (_atDescriptionStart)
        {
            _atDescriptionStart = false;
            if (IsWordStart(Current))
            {
                var end = _position;
                while (end < _source.Length && IsWordPart(_source[end]))
                {
                    end++;
                }

                if (TokenFacts.GetKeywordKind(_source.ToString(TextSpan.FromBounds(_position, end)), _languageVersion) is { } keyword
                    && TokenFacts.IsDeclarationKindKeyword(keyword))
                {
                    _inDescription = false;
                    return LexToken();
                }
            }
        }

        if (Current == ':' && Peek(1) == ':')
        {
            // A description never contains '::'. This one belongs to the next declaration: the current
            // description is missing its ':'. Stay in description mode for the new declaration; the parser
            // gives the words before '::' back to the new declaration's name.
            return Fixed(TokenKind.DoubleColon, 2);
        }

        if (Current == ':')
        {
            _inDescription = false;
            return Fixed(TokenKind.Colon, 1);
        }

        if (IsWordPart(Current))
        {
            while (!AtEnd && IsWordPart(Current))
            {
                _position++;
            }
        }
        else
        {
            _position += CharacterLength();
        }

        var span = TextSpan.FromBounds(start, _position);
        var kind = IsWordPart(_source[start]) ? TokenKind.DescriptionWord : TokenKind.DescriptionSymbol;
        return new Token(kind, span, _source.ToString(span));
    }

    private int CharacterLength() => char.IsHighSurrogate(Current) && char.IsLowSurrogate(Peek(1)) ? 2 : 1;

    /// <summary>
    /// Reads whitespace, line breaks and comments. Trailing trivia stops after the first line break,
    /// so a comment at the end of a line stays with the token on that line.
    /// </summary>
    private ImmutableArray<SyntaxTrivia> ReadTrivia(bool trailing)
    {
        var trivia = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        while (!AtEnd)
        {
            var start = _position;
            if (_strings.Count > 0 && AtEndOfStringLine())
            {
                break;
            }

            if (Current is '\r' or '\n')
            {
                _position += Current == '\r' && Peek(1) == '\n' ? 2 : 1;
                trivia.Add(Trivia(SyntaxTriviaKind.EndOfLine, start));
                if (trailing)
                {
                    break;
                }
            }
            else if (start == 0 && Current == ByteOrderMark)
            {
                _position++;
                trivia.Add(Trivia(SyntaxTriviaKind.Whitespace, start));
            }
            else if (char.IsWhiteSpace(Current))
            {
                while (!AtEnd && char.IsWhiteSpace(Current) && Current is not '\r' and not '\n')
                {
                    _position++;
                }

                trivia.Add(Trivia(SyntaxTriviaKind.Whitespace, start));
            }
            else if (Current == CommentDelimiter)
            {
                trivia.Add(ReadComment());
            }
            else
            {
                break;
            }
        }

        return trivia.ToImmutable();
    }

    /// <summary>
    /// G-LEX-1: a comment is a backtick, any text (including line breaks), and the next backtick.
    /// Comments do not nest and have no escapes. An unterminated comment runs to the end of the
    /// document and is reported (RL0005); its text is still kept as comment trivia.
    /// </summary>
    /// <summary>Whether the line ends here, which also ends every string. A comment that goes on to another line does too.</summary>
    private bool AtEndOfStringLine()
    {
        if (AtEnd || Current is '\r' or '\n')
        {
            return true;
        }

        if (Current != CommentDelimiter)
        {
            return false;
        }

        for (var offset = 1; _position + offset < _source.Length; offset++)
        {
            if (Peek(offset) is CommentDelimiter)
            {
                return false;
            }

            if (Peek(offset) is '\r' or '\n')
            {
                return true;
            }
        }

        return true;
    }

    private SyntaxTrivia ReadComment()
    {
        var start = _position;
        _position++; // opening delimiter
        while (!AtEnd && Current != CommentDelimiter)
        {
            _position++;
        }

        if (AtEnd)
        {
            _diagnostics.Report(DiagnosticDescriptors.UnterminatedComment, new SourceLocation(_source, new TextSpan(start, 1)));
        }
        else
        {
            _position++; // closing delimiter
        }

        return Trivia(SyntaxTriviaKind.Comment, start);
    }

    private SyntaxTrivia Trivia(SyntaxTriviaKind kind, int start)
    {
        var span = TextSpan.FromBounds(start, _position);
        return new SyntaxTrivia(kind, span, _source.ToString(span));
    }

    private Token Fixed(TokenKind kind, int length)
    {
        var span = new TextSpan(_position, length);
        _position += length;
        return new Token(kind, span, _source.ToString(span));
    }

    /// <summary>
    /// G-LEX-3: digits, optionally a '.' and more digits. A period is part of a number only when a digit
    /// follows it; otherwise it is left as a <see cref="TokenKind.Period"/> (a terminator).
    /// The sign is never part of the number: '-' is its own token.
    /// </summary>
    private Token LexNumber()
    {
        var start = _position;
        while (char.IsAsciiDigit(Current))
        {
            _position++;
        }

        if (Current == '.' && char.IsAsciiDigit(Peek(1)))
        {
            _position++;
            while (char.IsAsciiDigit(Current))
            {
                _position++;
            }
        }

        var span = TextSpan.FromBounds(start, _position);
        var text = _source.ToString(span);
        return new Token(TokenKind.Number, span, text, RedeNumber.FromSource(text));
    }

    /// <summary>
    /// G-LEX-4: a string is text between double quotes, on one line. Escapes: <c>\"</c>, <c>\\</c>, <c>\n</c>,
    /// <c>\t</c>. An unterminated string ends at the line break (RL0002).
    /// G-LEX-5: at <c>\(</c> the token ends, and the value's tokens follow. <paramref name="kind"/> is
    /// <see cref="TokenKind.String"/> at the opening quote and <see cref="TokenKind.StringEnd"/> at the <c>)</c> after a value,
    /// and changes if a value follows.
    /// </summary>
    private Token LexString(TokenKind kind, int stringStart)
    {
        var start = _position;
        _position++; // the opening quote, or the ')'
        var value = new System.Text.StringBuilder();

        while (true)
        {
            if (AtEnd || Current is '\n' or '\r')
            {
                ReportUnclosedString(stringStart);
                break;
            }

            if (Current == '"')
            {
                _position++;
                break;
            }

            if (Current != '\\')
            {
                value.Append(Current);
                _position++;
                continue;
            }

            var escapeStart = _position;
            var escaped = Peek(1);
            if (escapeStart + 1 >= _source.Length || escaped is '\n' or '\r')
            {
                _position++; // the backslash; the loop then reports the unterminated string
                continue;
            }

            _position += 2;
            switch (escaped)
            {
                case '"': value.Append('"'); break;
                case '\\': value.Append('\\'); break;
                case 'n': value.Append('\n'); break;
                case 't': value.Append('\t'); break;
                case '(':
                    _strings.Push((stringStart, 0));
                    return Finish(kind == TokenKind.String ? TokenKind.StringStart : TokenKind.StringMiddle);
                default:
                    _diagnostics.Report(DiagnosticDescriptors.InvalidEscapeSequence, new SourceLocation(_source, new TextSpan(escapeStart, 2)), escaped);
                    value.Append(escaped);
                    break;
            }
        }

        return Finish(kind);

        Token Finish(TokenKind finished)
        {
            var span = TextSpan.FromBounds(start, _position);
            return new Token(finished, span, _source.ToString(span), value.ToString());
        }
    }

    /// <summary>
    /// G-LEX-5: a token that has another meaning while a string's value is read, or null for an ordinary one. The value's
    /// closing <c>)</c> continues the string. The end of the line, or a quote that has no partner, ends it.
    /// </summary>
    private Token? LexInString()
    {
        var (stringStart, openParentheses) = _strings.Pop();
        if (AtEndOfStringLine())
        {
            ReportUnclosedString(stringStart);
            _reportedUnclosed = _strings.Count > 0;
            return new Token(TokenKind.StringEnd, new TextSpan(_position, 0), string.Empty, string.Empty);
        }

        switch (Current)
        {
            case ')' when openParentheses == 0:
                return LexString(TokenKind.StringEnd, stringStart);

            case '"' when !CanOpenString():
                return Fixed(TokenKind.StringEnd, 1) with { Value = string.Empty };

            case '(' or ')':
                openParentheses += Current == '(' ? 1 : -1;
                break;
        }

        _strings.Push((stringStart, openParentheses));
        return null;
    }

    /// <summary>
    /// Whether the current quote can open a string, since another quote or a <c>\(</c> follows it on this line. If not, it
    /// closes the string whose value is being read, and only the value's <c>)</c> is missing.
    /// </summary>
    private bool CanOpenString()
    {
        for (var offset = 1; _position + offset < _source.Length && Peek(offset) is not '\r' and not '\n'; offset++)
        {
            if (Peek(offset) == '"' || (Peek(offset) == '\\' && Peek(offset + 1) == '('))
            {
                return true;
            }
        }

        return false;
    }

    private void ReportUnclosedString(int start)
    {
        if (!_reportedUnclosed)
        {
            _diagnostics.Report(DiagnosticDescriptors.UnterminatedString, new SourceLocation(_source, TextSpan.FromBounds(start, _position)));
        }

        _reportedUnclosed = _strings.Count > 0;
    }

    /// <summary>G-LEX-2: a word is a letter or '_' followed by letters, digits or '_'. Keywords are reserved words, and the
    /// language version decides which there are.</summary>
    private Token LexWordOrKeyword()
    {
        var start = _position;
        while (IsWordPart(Current))
        {
            _position++;
        }

        var span = TextSpan.FromBounds(start, _position);
        var text = _source.ToString(span);
        return new Token(TokenFacts.GetKeywordKind(text, _languageVersion) ?? TokenKind.Word, span, text);
    }
}
