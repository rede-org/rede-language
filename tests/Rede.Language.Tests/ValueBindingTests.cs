using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Syntax;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>
/// The values of language 0.2, bound in the logic of an operation that requires one of each context below. A value is
/// written out as in <see cref="IrPrinter"/>, on one line and with parentheses.
/// </summary>
public class ValueBindingTests
{
    private const string Declarations = """
        Text :: a String : context.
        Label :: String, String : context itself, color.
        Score :: a Num : context.
        Bonus :: a Num and a String : context itself, reason.
        Points :: Num : record.
        Point :: Num, Num : record x, y.
        Segment :: from one Point to another Point : context start, finish.
        Nested :: a Points : context.
        Started :: context.
        Visitor :: a String and a Num : context first name, visits.

        """;

    private static AnalysisResult Analyze(string logic, string version = "0.2") =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents =
            [
                SourceText.From(Declarations, "declarations.rede"),
                SourceText.From(
                    $"Try :: Text, Label, Score, Bonus, Segment, Nested, Started, Visitor : operation <text, label, score, bonus, segment, nested, started, visitor>? {logic}.",
                    "main.rede"),
            ],
            Options = new AnalysisOptions { LanguageVersion = version },
        });

    private static string Body(AnalysisResult result)
    {
        var printed = IrPrinter.Print(result.Program).ReplaceLineEndings("\n");
        var lines = printed[(printed.IndexOf("    body\n", StringComparison.Ordinal) + 9)..].TrimEnd().Split('\n');
        return string.Join("; ", Statements(lines));
    }

    /// <summary>Folds the printed tree: what is indented below a line goes in parentheses after it.</summary>
    private static IEnumerable<string> Statements(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count;)
        {
            var indent = lines[i].TakeWhile(c => c == ' ').Count();
            var children = lines.Skip(i + 1).TakeWhile(l => l.TakeWhile(c => c == ' ').Count() > indent).ToList();
            var line = lines[i].Trim().Replace("$app:", "", StringComparison.Ordinal);
            yield return children.Count == 0 ? line : $"{line} ({string.Join(", ", Statements(children))})";
            i += children.Count + 1;
        }
    }

    private static void AssertBinds(string logic, string expected)
    {
        var result = Analyze(logic);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(expected, Body(result));
    }

    private static void AssertReports(string logic, params string[] codes) =>
        Assert.Equal(codes, Analyze(logic).Diagnostics.Select(d => d.Code));

    private static void AssertMessage(string logic, string code, string message)
    {
        var diagnostic = Assert.Single(Analyze(logic).Diagnostics);
        Assert.Equal((code, message), (diagnostic.Code, diagnostic.Message));
    }

    // ---- L014: reading data ----

    [Theory]
    [InlineData("evaluate visitor(first name) as Text", "evaluate (as Text (read first name : String (input visitor : Visitor)))")]
    [InlineData("evaluate visitor (first  name) as Text", "evaluate (as Text (read first name : String (input visitor : Visitor)))")]
    [InlineData("evaluate segment(start)(x) as Score", "evaluate (as Score (read x : Num (read start : Point (input segment : Segment))))")]
    [InlineData("evaluate score as Bonus", "evaluate (as Bonus (read itself : Num (input score : Score)))")]
    [InlineData("evaluate bonus as Score", "evaluate (as Score (read itself : Num (input bonus : Bonus)))")]
    public void Reads_data(string logic, string expected) => AssertBinds(logic, expected);

    [Theory]
    [InlineData("evaluate segment(middle) as Score", "The context 'Segment' has no data called 'middle'; it has 'start', 'finish'.")]
    [InlineData("evaluate segment(start)(z) as Score", "The record 'Point' has no data called 'z'; it has 'x', 'y'.")]
    [InlineData("evaluate score(value) as Score", "The context 'Score' has no data called 'value'; it has only a primary value, which is used without parentheses.")]
    [InlineData("evaluate score(itself) as Score", "The context 'Score' has no data called 'itself'; it has only a primary value, which is used without parentheses.")]
    [InlineData("evaluate started(x) as Score", "The context 'Started' has no data called 'x'; it has none.")]
    [InlineData("evaluate \"a\"(length) as Score", "A String has no data called 'length'; it has none.")]
    public void Names_the_data_there_is(string logic, string message) => AssertMessage(logic, "RL2017", message);

    [Theory]
    [InlineData("evaluate segment(start)", "RL2012")]           // a record can't be evaluated
    [InlineData("evaluate text as Score", "RL2011")]            // its primary value is text
    [InlineData("evaluate started as Score", "RL2011")]         // it has none
    [InlineData("evaluate visitor(visits) as Text", "RL2011")]
    [InlineData("evaluate visitor(visits as Score", "RL1001")]
    [InlineData("evaluate segment() as Score", "RL1010")]
    [InlineData("evaluate segment(1) as Score", "RL1010")]
    [InlineData("evaluate person(name) as Text", "RL2014")]
    public void Reports_mistakes_when_reading(string logic, params string[] codes) => AssertReports(logic, codes);

    [Theory]
    [InlineData("evaluate visitor(first name) as Text")]
    [InlineData("evaluate score as Bonus")]
    public void A_0_1_program_is_told_which_version_a_value_needs(string logic) =>
        Assert.Equal(["RL9002"], Analyze(logic, "0.1").Diagnostics.Select(d => d.Code));

    [Fact]
    public void Values_can_be_deep_inside_each_other_up_to_a_limit()
    {
        string Chain(int length) => "Node :: a Leaf : context leaf.\nLeaf :: Num : record.\nTry :: a Node : operation <n>? evaluate n"
            + string.Concat(Enumerable.Repeat("(leaf)", length)) + ".";
        AnalysisResult Analyze(int length) =>
            RedeAnalyzer.Analyze(new AnalysisInput { Documents = [SourceText.From(Chain(length))] });

        Assert.Equal(["RL2017"], Analyze(Parser.MaxValueDepth - 1).Diagnostics.Select(d => d.Code));
        Assert.Equal(["RL1012", "RL2017"], Analyze(100_000).Diagnostics.Select(d => d.Code).Order());
    }

    [Fact]
    public void Serializes_reads()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(Analyze("evaluate segment(start)(x) as Score").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"value\":{\"kind\":\"read\",\"value\":{\"kind\":\"read\",\"value\":{\"kind\":\"input\"", json);
        Assert.Contains("\"name\":\"start\",\"type\":\"$app:Point\"", json);
    }
}
