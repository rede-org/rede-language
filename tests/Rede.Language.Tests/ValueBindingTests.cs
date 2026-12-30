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
    [InlineData("evaluate score + massage")]
    [InlineData("evaluate -score")]
    [InlineData("evaluate (score)")]
    [InlineData("evaluate score to Text")]
    [InlineData("evaluate 7 to Text")]
    [InlineData("evaluate \"7\" to Score")]
    [InlineData("evaluate visitor(visits) to Text")]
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

    [Theory]
    [InlineData("(", "score", ")")]
    [InlineData("score + (", "score", ")")]
    [InlineData("(-", "score", ")")]
    [InlineData("", "score", " + score")]
    [InlineData("", "score", " * 2")]
    [InlineData("", "score", " as Score")]
    public void No_value_can_use_up_the_stack(string before, string value, string after)
    {
        string Repeat(int count) =>
            $"evaluate {string.Concat(Enumerable.Repeat(before, count))}{value}{string.Concat(Enumerable.Repeat(after, count))}";

        AssertReports(Repeat(40));
        AssertReports(Repeat(20_000), "RL1012");
    }

    // ---- L013: arithmetic ----

    [Theory]
    [InlineData("score + 1", "operator add : Score (input score : Score, literal Num 1)")]
    [InlineData("score - bonus", "operator subtract : Score (input score : Score, read itself : Num (input bonus : Bonus))")]
    [InlineData("score + bonus * 2", "operator add : Score (input score : Score, read itself : Num (operator multiply : Bonus (input bonus : Bonus, literal Num 2)))")]
    [InlineData("score - 1 - 2", "operator subtract : Score (operator subtract : Score (input score : Score, literal Num 1), literal Num 2)")]
    [InlineData("score / 2 % 3", "operator remainder : Score (operator divide : Score (input score : Score, literal Num 2), literal Num 3)")]
    [InlineData("(1 + 2) as Score", "as Score (operator add : Num (literal Num 1, literal Num 2))")]
    [InlineData("score + 2 as Bonus", "operator add : Score (input score : Score, read itself : Num (as Bonus (literal Num 2)))")]
    [InlineData("score as Bonus as Score", "as Score (read itself : Num (as Bonus (read itself : Num (input score : Score))))")]
    [InlineData("-score", "negative : Score (input score : Score)")]
    [InlineData("-(1) as Score", "as Score (negative : Num (literal Num 1))")]
    [InlineData("score - -1", "operator subtract : Score (input score : Score, literal Num -1)")]
    [InlineData("score-1", "operator subtract : Score (input score : Score, literal Num 1)")]
    [InlineData("-segment(start)(x) as Score", "as Score (negative : Num (read x : Num (read start : Point (input segment : Segment))))")]
    [InlineData("(score)", "input score : Score")]
    public void Calculates(string value, string expected) => AssertBinds("evaluate " + value, $"evaluate ({expected})");

    [Theory]
    [InlineData("score / 0", "RL2019")]
    [InlineData("score % (-0.0)", "RL2019")]
    [InlineData("score / score")]
    [InlineData("score + \"2\"", "RL2018")]
    [InlineData("text * 2", "RL2018")]
    [InlineData("\"a\" * \"b\"", "RL2018", "RL2018")]
    [InlineData("score + segment(start)", "RL2010")]
    [InlineData("nested + 1", "RL2018")]                        // a Points, which holds a Num: one step only
    [InlineData("-text", "RL2018")]
    [InlineData("1 + 2", "RL2012")]
    [InlineData("1 + score", "RL2012")]
    [InlineData("score + massage", "RL2014")]
    [InlineData("score + ", "RL1009")]
    [InlineData("score - - - 1", "RL1009")]
    [InlineData("(score + 1", "RL1001")]
    [InlineData("()", "RL1009")]
    public void Reports_mistakes_in_arithmetic(string value, params string[] codes) => AssertReports("evaluate " + value, codes);

    [Fact]
    public void Explains_mistakes_in_arithmetic()
    {
        AssertMessage("evaluate segment + 1", "RL2010", "'Segment' has no primary value, so '+' can't be used with it.");
        AssertMessage("evaluate visitor + 1", "RL2010",
            "'Visitor' has no primary value, so '+' can't be used with it; name one of its data instead, such as 'visitor(visits)'.");
        AssertMessage("evaluate score * text", "RL2018",
            "'*' works with numbers, but its right side is the context 'Text', whose primary value is a String.");
        AssertMessage("evaluate 1 + 2 as Score", "RL2012",
            "Only contexts can be evaluated, but this is a Num; 'as' applies first, so put what comes before it in parentheses.");
    }

    [Fact]
    public void Serializes_arithmetic()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(Analyze("evaluate -score / 2").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"kind\":\"operator\",\"operator\":\"divide\",\"left\":{\"kind\":\"negative\",\"value\":{\"kind\":\"input\"", json);
    }

    // ---- L018: converting ----

    [Theory]
    [InlineData("7 to Text", "as Text (convert : String (literal Num 7))")]
    [InlineData("7 to String as Text", "as Text (convert : String (literal Num 7))")]
    [InlineData("score to Text", "as Text (convert : String (read itself : Num (input score : Score)))")]
    [InlineData("(score + 1) to Text", "as Text (convert : String (read itself : Num (operator add : Score (input score : Score, literal Num 1))))")]
    [InlineData("score + 1 as Bonus", "operator add : Score (input score : Score, read itself : Num (as Bonus (literal Num 1)))")]
    public void Converts(string value, string expected) => AssertBinds("evaluate " + value, $"evaluate ({expected})");

    [Theory]
    [InlineData("7 to Score", "RL2021", "A Num doesn't need converting to 'Score'; use 'as Score'.")]
    [InlineData("bonus to Score", "RL2021", "The context 'Bonus' doesn't need converting to 'Score'; use 'as Score'.")]
    [InlineData("score to Num as Score", "RL2021", "The context 'Score' doesn't need converting to 'Num'; leave out 'to Num'.")]
    [InlineData("\"7\" to Score", "RL2020", "A String can't be converted to 'Score'; only a number can be converted, and only to text.")]
    [InlineData("segment to Text", "RL2020", "The context 'Segment' can't be converted to 'Text'; only a number can be converted, and only to text.")]
    [InlineData("score to Segment", "RL2010", "'Segment' has no primary value, so nothing can be converted to it.")]
    [InlineData("score to text", "RL2008", "No context or record named 'text' is declared.")]
    [InlineData("score to Try", "RL2009", "'Try' is an operation, but a context or record is required here.")]
    [InlineData("7 as Text", "RL2011", "A Num can't be used as 'Text', whose primary value is a String; use 'to Text' to convert it.")]
    [InlineData("score as Text", "RL2011", "The context 'Score' can't be used as 'Text', whose primary value is a String; use 'to Text' to convert it.")]
    [InlineData("7 to String", "RL2012", "Only contexts can be evaluated, but this is a String; use 'as' to treat a value as a context.")]
    [InlineData("7 to", "RL1010", "Expected a name but found '.'.")]
    public void Explains_mistakes_in_converting(string value, string code, string message) => AssertMessage("evaluate " + value, code, message);

    [Fact]
    public void Serializes_conversions()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(Analyze("evaluate 7 to Text").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"kind\":\"as\",\"value\":{\"kind\":\"convert\",\"value\":{\"kind\":\"literal\"", json);
    }

    [Fact]
    public void Serializes_reads()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(Analyze("evaluate segment(start)(x) as Score").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"value\":{\"kind\":\"read\",\"value\":{\"kind\":\"read\",\"value\":{\"kind\":\"input\"", json);
        Assert.Contains("\"name\":\"start\",\"type\":\"$app:Point\"", json);
    }
}
