using System.Text;
using Rede.Language.Analysis;
using Rede.Language.Lexing;
using Rede.Language.Syntax;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>
/// The syntax tree must be lossless: it reproduces the source exactly, and its tokens and trivia cover
/// every character exactly once, in order. Editing tools depend on this to turn model edits back into source.
/// These tests are grammar-independent in spirit and must keep passing as the grammar grows.
/// </summary>
public class LosslessSyntaxTests
{
    private static void AssertLossless(string text)
    {
        foreach (var version in LanguageVersion.Supported)
        {
            AssertLossless(text, version);
        }
    }

    private static void AssertLossless(string text, LanguageVersion version)
    {
        var tree = SyntaxTree.Parse(SourceText.From(text), version);

        Assert.Equal(text, tree.Root.ToFullString());

        // Tokens and trivia tile the source: contiguous, in order, and matching the source text.
        var position = 0;
        foreach (var token in tree.Root.DescendantTokens())
        {
            foreach (var trivia in token.LeadingTrivia)
            {
                position = AssertPiece(text, position, trivia.Span, trivia.Text);
            }

            position = AssertPiece(text, position, token.Span, token.Text);

            foreach (var trivia in token.TrailingTrivia)
            {
                position = AssertPiece(text, position, trivia.Span, trivia.Text);
            }
        }

        Assert.Equal(text.Length, position);
    }

    private static int AssertPiece(string text, int expectedStart, TextSpan span, string pieceText)
    {
        Assert.Equal(expectedStart, span.Start);
        Assert.Equal(text.Substring(span.Start, span.Length), pieceText);
        return span.End;
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \t ")]
    [InlineData("`only a comment`")]
    [InlineData("``")]
    [InlineData("\uFEFFSome Num :: Num : context.")]
    [InlineData("A :: operation when initialized? evaluate < \"a\" as B , `c` \"d\" as E >\n.")]
    [InlineData("A :: operation? evaluate <\"a\" as B, .")]
    [InlineData("`a comment\r\nacross lines` A :: Num : context.")]
    [InlineData("A :: Num : context. `unterminated comment\n B.")]
    [InlineData("Some Num :: Num : context itself[-1].\r\n`trailing`\n")]
    [InlineData("Position :: a 2D location, \"really\"; 2.5 - ok! : context x[-1], y[-1].")]
    [InlineData("A :: Num `inside` and Num : record x,\n  y.")]
    [InlineData("A :: Num : context x\nB :: Num : context y.")]
    [InlineData("A :: Num : context x 5 6.\nB.")]
    [InlineData(". , ] [ - :: : 1 context record itself")]
    [InlineData("# @ $")]
    [InlineData("A # :: Num : context.")]
    [InlineData("A :: never ends")]
    [InlineData("A :: Num : context x[.")]
    [InlineData("😀 A :: Num : context.")]
    [InlineData("x `comment without newline`")]
    [InlineData("Output Hello World ::\r\n    operation when initialized?\r\n        evaluate \"Hello World!\" as Console Message.")]
    [InlineData("Greet :: greets a Visitor : operation <visitor> when initialized? evaluate \"x\" as Message, evaluate \"y\".")]
    [InlineData("A :: operation when x? evaluate as. B :: operation <> when initialized.")]
    [InlineData("A :: a B : operation <b>? evaluate b ( first  name ) (x)`c`(itself) as C, evaluate b(, evaluate b(1).")]
    [InlineData("A :: a B : operation <b>? evaluate - b * ( 2 `c` + b )(x) % 3 as C, evaluate (b + , evaluate ((b) - .")]
    [InlineData("A :: a B : operation <b>? evaluate 1 to String to C as D, evaluate \"a\" to, evaluate b to B.")]
    [InlineData("A :: a B : operation <b>? evaluate \"x \\( b `c` ) y \\(\"z \\(b)\")\" as C, evaluate \"\\(b 1 2)\" as C, evaluate \"\\(b\" as C.")]
    [InlineData("A :: a B : operation <b> when b >= 1, when not b (x) = \"\\(b)\" `c`, when 0 < b < 5, when b, when , when not? evaluate b.")]
    [InlineData("A :: a B : operation <b>? b is 1, b (x) ( y , z ) is { 1 , itself `c` }, b(x is 2, b + 1 is 3, (b) is, is b, b(x, y)(z) is {}, 5 is {1.")]
    [InlineData("A :: a B : operation <b>? c is B, d is B [ ], evaluate e is B [1, x [2] , y[P [ z[3]]]], evaluate f is, evaluate is 5, evaluate b(x) is 5, B [1, , B [x[, B[.")]
    [InlineData("A :: a B : operation <b> before all , after `c` C  D, before, after all all, with C, without `c` D E, with, without all, before all.\nE :: operation after\nF :: operation before all")]
    [InlineData("A :: a B : context; always this > 1 ;always; always a, b; this a : => 1. C :: A : operation <d> verify d, verify , when verify? verify is always")]
    [InlineData("A :: a B : context; this a Num , b A : c , d => c a 1 + 2, b  this ; this a A : e => True 3; this b : f. C :: A : operation <d> when d a 1, b d, when d a 1, when d a (2) , 3? e is d a d, f is 1")]
    [InlineData("A :: a B : context; this is a, b : => this(c) = 1; this , x : (y) => ; this: . C :: A : operation <d> when d is a, b, when d is a, d is so much? d is d is a, b, evaluate <d is a, b> [d")]
    [InlineData("A :: a B : operation <b> when not b && b(c) >= 1 || (b = True), when 1 < 2 < 3 && not, when b is 2 : x? b is b > 1 = 2 & 1 | || &&, evaluate <b > 1>")]
    [InlineData("A :: a Bool : context x[True], y[ False], z[-True].\nB :: operation <a>? a is True, evaluate False as -True True")]
    [InlineData("A [B] :: operation default, when default when\nC [B] :: operation when default? evaluate b.")]
    [InlineData("A [ B `c` C ] :: operation? evaluate b\nD [E] :: operation.\nF [E, G] :: context x[1]\nH [] :: a\nI [J] :: K [1] :: L [M\n] :: [N] :: operation.")]
    [InlineData("A :: a String : context x[\"a \\(b) c\"], y[\"\\(].\nB :: context.")]
    [InlineData("A :: a B : operation <b>? evaluate \"x \\(b \"\\(\n as C.")]
    [InlineData("A :: operation when initialized? evaluate \"unterminated\n B :: context.")]
    public void Reproduces_the_source_exactly(string text) => AssertLossless(text);

    [Fact]
    public void Reproduces_random_input_exactly()
    {
        string[] pieces =
        [
            "A", "Some", "Num", "x", "_y", "1", "2.5", "context", "record", "itself", "::", ":", ",", ".", "[", "]", "(", ")", "\"a \\(", "\\(", "\"", "{", "}", "=", "<=", ">=", "+", "-", "*", "/", "%",
            "\"", "\"text\"", "'", "!", "operation", "when", "initialized", "evaluate", "as", "is", "to", "not", "before", "after", "all", "with", "without", "default", "this", "True", "False", "?", "<", ">", " ", "\t", "\n", "\r\n", "\r", "`", "`c`", "`multi\nline`", "/", "#", "😀", " ",
        ];
        var random = new Random(20261213);

        for (var i = 0; i < 3000; i++)
        {
            var builder = new StringBuilder();
            var length = random.Next(0, 24);
            for (var j = 0; j < length; j++)
            {
                builder.Append(pieces[random.Next(pieces.Length)]);
            }

            AssertLossless(builder.ToString());
        }
    }

    [Fact]
    public void Attaches_trivia_by_line()
    {
        var tree = SyntaxTree.Parse("A :: Num : context. `note`\n  B :: Num : context.");
        var tokens = tree.Root.DescendantTokens().ToList();

        var firstPeriod = tokens.First(t => t.Kind == TokenKind.Period);
        Assert.Equal(
            [SyntaxTriviaKind.Whitespace, SyntaxTriviaKind.Comment, SyntaxTriviaKind.EndOfLine],
            firstPeriod.TrailingTrivia.Select(t => t.Kind));

        var b = tokens.First(t => t.Text == "B");
        Assert.Equal([SyntaxTriviaKind.Whitespace], b.LeadingTrivia.Select(t => t.Kind));
    }

    [Fact]
    public void Keeps_unusable_text_as_skipped_trivia()
    {
        var tree = SyntaxTree.Parse("A # :: Num : context.");
        var doubleColon = tree.Root.DescendantTokens().Single(t => t.Kind == TokenKind.DoubleColon);

        var skipped = Assert.Single(doubleColon.LeadingTrivia, t => t.Kind == SyntaxTriviaKind.SkippedText);
        Assert.Equal("#", skipped.Text);
    }

    [Fact]
    public void Node_full_span_includes_trivia()
    {
        var tree = SyntaxTree.Parse("  A :: Num : context. `c`\n");
        var declaration = Assert.Single(tree.Root.Declarations);

        Assert.Equal(new TextSpan(2, 19), declaration.Span);
        Assert.Equal(new TextSpan(0, 26), declaration.FullSpan);
        Assert.Equal("  A :: Num : context. `c`\n", declaration.ToFullString());
    }
}
