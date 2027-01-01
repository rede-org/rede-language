using Rede.Language.Analysis;
using Rede.Language.Diagnostics;
using Rede.Language.Lexing;
using Rede.Language.Text;
using static Rede.Language.Tests.Numbers;

namespace Rede.Language.Tests;

public class SourceTextTests
{
    // "ab\r\nc\nd": a=0 b=1 \r=2 \n=3 c=4 \n=5 d=6
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2, 0, 2)]
    [InlineData(4, 1, 0)]
    [InlineData(5, 1, 1)]
    [InlineData(6, 2, 0)]
    [InlineData(7, 2, 1)]
    public void Maps_offsets_to_lines(int offset, int line, int column)
    {
        var text = SourceText.From("ab\r\nc\nd");
        Assert.Equal(new LinePosition(line, column), text.GetLinePosition(offset));
    }

    [Fact]
    public void Handles_all_line_endings()
    {
        var text = SourceText.From("a\rb\r\nc\nd");
        Assert.Equal(4, text.LineCount);
        Assert.Equal(new LinePosition(3, 0), text.GetLinePosition(text.Length - 1));
    }
}

public class LexerTests
{
    private static (List<Token> Tokens, DiagnosticBag Diagnostics) Lex(string text, LanguageVersion? version = null)
    {
        var diagnostics = new DiagnosticBag();
        return ([.. Lexer.Lex(SourceText.From(text), version ?? LanguageVersion.Latest, diagnostics)], diagnostics);
    }

    private static List<SyntaxTrivia> AllTrivia(IEnumerable<Token> tokens) =>
        [.. tokens.SelectMany(t => t.LeadingTrivia.Concat(t.TrailingTrivia))];

    private static List<(TokenKind, string)> KindsAndText(IEnumerable<Token> tokens) =>
        [.. tokens.Select(t => (t.Kind, t.Text))];

    // ---- G-LEX-2, G-LEX-3 and declaration symbols ----

    [Fact]
    public void Lexes_a_declaration()
    {
        var (tokens, diagnostics) = Lex("Some Num :: Num : context itself[-1].");

        Assert.Empty(diagnostics);
        Assert.Equal(
            [
                (TokenKind.Word, "Some"), (TokenKind.Word, "Num"), (TokenKind.DoubleColon, "::"),
                (TokenKind.DescriptionWord, "Num"), (TokenKind.Colon, ":"), (TokenKind.ContextKeyword, "context"),
                (TokenKind.ItselfKeyword, "itself"), (TokenKind.OpenBracket, "["), (TokenKind.Minus, "-"),
                (TokenKind.Number, "1"), (TokenKind.CloseBracket, "]"), (TokenKind.Period, "."), (TokenKind.EndOfFile, ""),
            ],
            KindsAndText(tokens));
        Assert.Equal(Num("1"), tokens[9].Value);
    }

    [Theory]
    [InlineData("record", TokenKind.RecordKeyword)]
    [InlineData("context", TokenKind.ContextKeyword)]
    [InlineData("itself", TokenKind.ItselfKeyword)]
    [InlineData("Context", TokenKind.Word)]
    [InlineData("Itself", TokenKind.Word)]
    [InlineData("operation", TokenKind.OperationKeyword)]
    [InlineData("when", TokenKind.WhenKeyword)]
    [InlineData("initialized", TokenKind.InitializedKeyword)]
    [InlineData("evaluate", TokenKind.EvaluateKeyword)]
    [InlineData("as", TokenKind.AsKeyword)]
    [InlineData("Evaluate", TokenKind.Word)]
    [InlineData("_private2", TokenKind.Word)]
    public void Keywords_are_lowercase_and_case_sensitive(string text, TokenKind expected) =>
        Assert.Equal(expected, Lex(text).Tokens[0].Kind);

    [Theory]
    [InlineData("before", TokenKind.BeforeKeyword)]
    [InlineData("after", TokenKind.AfterKeyword)]
    [InlineData("all", TokenKind.AllKeyword)]
    [InlineData("with", TokenKind.WithKeyword)]
    [InlineData("without", TokenKind.WithoutKeyword)]
    [InlineData("default", TokenKind.DefaultKeyword)]
    [InlineData("this", TokenKind.ThisKeyword)]
    [InlineData("True", TokenKind.TrueKeyword)]
    [InlineData("False", TokenKind.FalseKeyword)]
    public void Words_that_became_keywords_in_0_3_are_ordinary_in_0_2(string text, TokenKind expected)
    {
        Assert.Equal(TokenKind.Word, Lex(text, LanguageVersion.V0_2_0).Tokens[0].Kind);
        Assert.Equal(expected, Lex(text, LanguageVersion.V0_3_0).Tokens[0].Kind);
    }

    [Theory]
    [InlineData("is", TokenKind.IsKeyword)]
    [InlineData("to", TokenKind.ToKeyword)]
    [InlineData("not", TokenKind.NotKeyword)]
    public void Words_that_became_keywords_in_0_2_are_ordinary_in_0_1(string text, TokenKind expected)
    {
        Assert.Equal(TokenKind.Word, Lex(text, LanguageVersion.V0_1_0).Tokens[0].Kind);
        Assert.Equal(expected, Lex(text, LanguageVersion.V0_2_0).Tokens[0].Kind);
    }

    [Theory]
    [InlineData("[2.5].", "2.5")]
    [InlineData("[2].", "2")]
    [InlineData("[10.25]", "10.25")]
    public void A_period_between_digits_belongs_to_the_number(string source, string numberText)
    {
        var (tokens, diagnostics) = Lex(source);

        Assert.Empty(diagnostics);
        var number = Assert.Single(tokens, t => t.Kind == TokenKind.Number);
        Assert.Equal(numberText, number.Text);
        Assert.Equal(Num(numberText), number.Value);
    }

    [Theory]
    [InlineData("x[1].")]
    [InlineData("x[1] .")]
    [InlineData("x.")]
    [InlineData("1.x")]
    public void Any_other_period_is_a_terminator(string source)
    {
        var (tokens, _) = Lex(source);
        Assert.Single(tokens, t => t.Kind == TokenKind.Period);
    }

    [Fact]
    public void The_minus_sign_is_its_own_token()
    {
        var (tokens, _) = Lex("[-12]");
        Assert.Equal([TokenKind.OpenBracket, TokenKind.Minus, TokenKind.Number, TokenKind.CloseBracket, TokenKind.EndOfFile], tokens.Select(t => t.Kind));
    }

    [Fact]
    public void A_single_colon_outside_a_description_is_a_colon()
    {
        var (tokens, _) = Lex(": ::");
        Assert.Equal([TokenKind.Colon, TokenKind.DoubleColon, TokenKind.EndOfFile], tokens.Select(t => t.Kind));
    }

    // ---- G-DATA-2: descriptions are prose ----

    [Fact]
    public void A_description_is_prose_up_to_the_next_colon()
    {
        var (tokens, diagnostics) = Lex("Line :: from one Point to another, e.g. \"start\" to end; length 2.5 - it's fine! : record start, end.");

        Assert.Empty(diagnostics);
        var description = tokens.SkipWhile(t => t.Kind != TokenKind.DoubleColon).Skip(1).TakeWhile(t => t.Kind != TokenKind.Colon).ToList();
        Assert.All(description, t => Assert.True(t.Kind is TokenKind.DescriptionWord or TokenKind.DescriptionSymbol));
        Assert.Equal(
            ["from", "one", "Point", "to", "another", "e", "g", "start", "to", "end", "length", "2", "5", "it", "s", "fine"],
            description.Where(t => t.Kind == TokenKind.DescriptionWord).Select(t => t.Text));
        var colonIndex = tokens.FindIndex(t => t.Kind == TokenKind.Colon);
        Assert.DoesNotContain(tokens.Take(colonIndex), t => t.Kind is TokenKind.Period or TokenKind.Comma or TokenKind.Bad);
        Assert.Equal(TokenKind.RecordKeyword, tokens[colonIndex + 1].Kind);
    }

    [Fact]
    public void Comments_work_inside_a_description()
    {
        var (tokens, diagnostics) = Lex("A :: Num `the primary value` and Num : context x, y.");

        Assert.Empty(diagnostics);
        Assert.Equal(["Num", "and", "Num"], tokens.Where(t => t.Kind == TokenKind.DescriptionWord).Select(t => t.Text));
        Assert.Equal("`the primary value`", Assert.Single(AllTrivia(tokens), t => t.Kind == SyntaxTriviaKind.Comment).Text);
    }

    [Fact]
    public void A_description_can_span_lines_and_ends_at_the_first_single_colon()
    {
        var (tokens, _) = Lex("A :: first line\nsecond line : context.");
        Assert.Equal(["first", "line", "second", "line"], tokens.Where(t => t.Kind == TokenKind.DescriptionWord).Select(t => t.Text));
        Assert.Equal(TokenKind.ContextKeyword, tokens[tokens.FindIndex(t => t.Kind == TokenKind.Colon) + 1].Kind);
    }

    [Fact]
    public void An_unfinished_description_runs_to_the_end_of_the_document()
    {
        var (tokens, diagnostics) = Lex("A :: no colon here.");
        Assert.Empty(diagnostics);
        Assert.Equal(TokenKind.EndOfFile, tokens[^1].Kind);
        Assert.DoesNotContain(tokens, t => t.Kind is TokenKind.Colon or TokenKind.Period);
    }

    // ---- G-LEX-4: strings ----

    [Theory]
    [InlineData("\"Hello World!\"", "Hello World!")]
    [InlineData("\"\"", "")]
    [InlineData("\"say \\\"hi\\\"\"", "say \"hi\"")]
    [InlineData(@"""a\nb\tc\\d""", "a\nb\tc\\d")]
    [InlineData("\"a ` b, c. d: e\"", "a ` b, c. d: e")]
    public void Lexes_strings(string source, string value)
    {
        var (tokens, diagnostics) = Lex(source);

        Assert.Empty(diagnostics);
        Assert.Equal(TokenKind.String, tokens[0].Kind);
        Assert.Equal(source, tokens[0].Text);
        Assert.Equal(value, tokens[0].Value);
        Assert.Empty(AllTrivia(tokens));
    }

    [Theory]
    [InlineData("\"never closed\nnext", "RL0002")]
    [InlineData(@"""bad \q escape""", "RL0003")]
    [InlineData(@"""Hello \(name", "RL0002")]
    [InlineData(@"""Hello \(", "RL0002")]
    [InlineData(@"""Hello \(name) and", "RL0002")]
    [InlineData(@"""a \(""b \(c", "RL0002")]
    [InlineData(@"""a \(""b \(c)"" ", "RL0002")]
    [InlineData(@"""a \(""b\""", "RL0002")]
    [InlineData("\"a \\(b `a comment\nof two lines` c", "RL0002")]
    public void Reports_string_errors(string source, string code)
    {
        var (_, diagnostics) = Lex(source);
        Assert.Equal(code, Assert.Single(diagnostics).Code);
    }

    // ---- G-LEX-5: strings with values ----

    [Theory]
    [InlineData(@"""a\(b)c""", "\"a\\(|b|)c\"|")]
    [InlineData(@"""\(a)\(b)""", "\"\\(|a|)\\(|b|)\"|")]
    [InlineData(@"""\((a)(b))""", "\"\\(|(|a|)|(|b|)|)\"|")]
    [InlineData(@"""a \( ""b \(c) \""d"" ) e"" f", "\"a \\(|\"b \\(|c|) \\\"d\"|) e\"|f|")]
    [InlineData(@"""\(a :: b)"" c :: d", "\"\\(|a|:|:|b|)\"|c|::|d|")]
    [InlineData(@"""\(name"" as X", "\"\\(|name|\"|as|X|")]           // the quote has no partner, so it ends the outer string
    [InlineData(@"""\(`a "" ) comment` b)""", "\"\\(|b|)\"|")]
    public void Lexes_strings_with_values(string source, string tokens)
    {
        var (lexed, diagnostics) = Lex(source);

        Assert.Empty(diagnostics);
        Assert.Equal(tokens, string.Join("|", lexed.Select(t => t.Text)));
    }

    [Theory]
    [InlineData("\"a \\(b\nc", 1)]
    [InlineData("\"a \\(b \"\\(c \"\\(\nc", 3)]
    public void Every_string_with_values_has_an_end(string source, int count)
    {
        var (tokens, diagnostics) = Lex(source);

        Assert.Equal("RL0002", Assert.Single(diagnostics).Code);
        Assert.Equal(count, tokens.Count(t => t.Kind == TokenKind.StringStart));
        Assert.Equal(count, tokens.Count(t => t.Kind == TokenKind.StringEnd && TokenFacts.IsUnclosedString(t)));
        Assert.Equal((TokenKind.Word, "c"), (tokens[^2].Kind, tokens[^2].Text));
    }

    // ---- G-OP-1: operation symbols, and declarations without a description ----

    [Fact]
    public void Lexes_hello_world()
    {
        var (tokens, diagnostics) = Lex("Output Hello World :: operation when initialized? evaluate \"Hello World!\" as Console Message.");

        Assert.Empty(diagnostics);
        Assert.Equal(
            [
                TokenKind.Word, TokenKind.Word, TokenKind.Word, TokenKind.DoubleColon, TokenKind.OperationKeyword,
                TokenKind.WhenKeyword, TokenKind.InitializedKeyword, TokenKind.Question, TokenKind.EvaluateKeyword,
                TokenKind.String, TokenKind.AsKeyword, TokenKind.Word, TokenKind.Word, TokenKind.Period, TokenKind.EndOfFile,
            ],
            tokens.Select(t => t.Kind));
    }

    [Theory]
    [InlineData("A :: operation.", TokenKind.OperationKeyword)]
    [InlineData("A :: context.", TokenKind.ContextKeyword)]
    [InlineData("A :: record.", TokenKind.RecordKeyword)]
    [InlineData("A :: contexts of data : context.", TokenKind.DescriptionWord)]
    [InlineData("A :: an operation : operation.", TokenKind.DescriptionWord)]
    public void A_kind_keyword_right_after_the_double_colon_means_no_description(string source, TokenKind afterDoubleColon)
    {
        var (tokens, _) = Lex(source);
        Assert.Equal(afterDoubleColon, tokens[tokens.FindIndex(t => t.Kind == TokenKind.DoubleColon) + 1].Kind);
    }

    [Fact]
    public void Lexes_parameter_brackets()
    {
        var (tokens, _) = Lex("A :: an X : operation <x>?");
        Assert.Equal(
            [TokenKind.OperationKeyword, TokenKind.LessThan, TokenKind.Word, TokenKind.GreaterThan, TokenKind.Question],
            tokens.SkipWhile(t => t.Kind != TokenKind.OperationKeyword).Take(5).Select(t => t.Kind));
    }

    // ---- G-LEX-1: comments ----

    [Theory]
    [InlineData("`hello`", "`hello`")]
    [InlineData("``", "``")]
    [InlineData("`spans\r\ntwo lines`", "`spans\r\ntwo lines`")]
    [InlineData("`may contain \"quotes\", // and ; symbols`", "`may contain \"quotes\", // and ; symbols`")]
    public void A_comment_is_everything_between_backticks(string source, string expectedComment)
    {
        var (tokens, diagnostics) = Lex(source);

        Assert.Empty(diagnostics);
        Assert.Equal(TokenKind.EndOfFile, Assert.Single(tokens).Kind);
        var comment = Assert.Single(AllTrivia(tokens));
        Assert.Equal(SyntaxTriviaKind.Comment, comment.Kind);
        Assert.Equal(expectedComment, comment.Text);
    }

    [Fact]
    public void A_comment_ends_at_the_next_backtick()
    {
        var (tokens, diagnostics) = Lex("a`one`b`two`c");

        Assert.Empty(diagnostics);
        Assert.Equal(["a", "b", "c", ""], tokens.Select(t => t.Text));
        Assert.Equal(["`one`", "`two`"], AllTrivia(tokens).Select(t => t.Text));
    }

    [Fact]
    public void Reports_an_unterminated_comment_and_keeps_it()
    {
        var (tokens, diagnostics) = Lex("a `never closed\nb.");

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("RL0005", diagnostic.Code);
        Assert.Equal(new TextSpan(2, 1), diagnostic.Location!.Span);
        Assert.Equal(["a", ""], tokens.Select(t => t.Text));
        Assert.Equal("`never closed\nb.", AllTrivia(tokens).Single(t => t.Kind == SyntaxTriviaKind.Comment).Text);
    }

    [Fact]
    public void Double_slash_is_not_a_comment()
    {
        var (tokens, diagnostics) = Lex("// a comment");

        Assert.Empty(diagnostics);
        Assert.Equal([TokenKind.Slash, TokenKind.Slash, TokenKind.Word], tokens.Take(3).Select(t => t.Kind));
    }

    [Fact]
    public void A_number_can_have_any_size()
    {
        var digits = new string('9', 40);
        var (tokens, diagnostics) = Lex($"a {digits} b");

        Assert.Empty(diagnostics);
        Assert.Equal(Num(digits), tokens[1].Value);
        Assert.Equal([TokenKind.Word, TokenKind.Number, TokenKind.Word, TokenKind.EndOfFile], tokens.Select(t => t.Kind));
    }

    [Fact]
    public void A_byte_order_mark_is_ignored_only_at_the_start()
    {
        var (tokens, diagnostics) = Lex("\uFEFFa");
        Assert.Empty(diagnostics);
        Assert.Equal(new TextSpan(1, 1), tokens[0].Span); // offsets still count it, as they do in the client's text

        Assert.Equal(["RL0001"], Lex("a \uFEFF b").Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void Reports_a_character_made_of_two_parts_once_and_whole()
    {
        var diagnostic = Assert.Single(Lex("a \U0001F600 b").Diagnostics);

        Assert.Equal(("RL0001", 2, 2), (diagnostic.Code, diagnostic.Location!.Span.Start, diagnostic.Location.Span.Length));
        Assert.Contains("\U0001F600", diagnostic.Message);
    }

    [Theory]
    [InlineData(@"""bad \q escape""", "bad q escape")]
    public void Keeps_the_text_of_an_invalid_escape(string source, string value) =>
        Assert.Equal(value, Lex(source).Tokens[0].Value);

    [Fact]
    public void Reports_unexpected_characters_and_continues()
    {
        var (tokens, diagnostics) = Lex("a # b");

        Assert.Equal(["RL0001"], diagnostics.Select(d => d.Code));
        Assert.Equal([TokenKind.Word, TokenKind.Bad, TokenKind.Word, TokenKind.EndOfFile], tokens.Select(t => t.Kind));
    }
}
