using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Syntax;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>
/// The values of language 0.2.0, bound in the logic of an operation that requires one of each context below. A value is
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

    private static AnalysisResult Analyze(string logic, string version = "0.2.0") =>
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

    /// <summary>Analyzes an operation with these qualifications and no logic.</summary>
    private static AnalysisResult AnalyzeCondition(string qualifications, string version = "0.2.0") =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents =
            [
                SourceText.From(Declarations, "declarations.rede"),
                SourceText.From($"Try :: Text, Score, Segment : operation <text, score, segment> {qualifications}.", "main.rede"),
            ],
            Options = new AnalysisOptions { LanguageVersion = version },
        });

    private static string Body(AnalysisResult result)
    {
        var printed = IrPrinter.Print(result.Program).ReplaceLineEndings("\n");
        return Fold(printed[(printed.IndexOf("    body\n", StringComparison.Ordinal) + 9)..]);
    }

    private static string Fold(string printed) => string.Join("; ", Statements(printed.TrimEnd().Split('\n')));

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
    [InlineData("evaluate \"\\(massage)\" as Text")]
    [InlineData("evaluate 7 to Text")]
    [InlineData("evaluate \"7\" to Score")]
    [InlineData("evaluate visitor(visits) to Text")]
    [InlineData("score is 5")]
    [InlineData("total is 5")]
    [InlineData("evaluate other is Score")]
    [InlineData("evaluate other is 5 as Score")]
    [InlineData("evaluate other is \"a\"")]
    [InlineData("evaluate Score")]
    [InlineData("evaluate Score [5]")]
    [InlineData("evaluate Visitor [visits[5]]")]
    [InlineData("visitor(visits) is 5")]
    [InlineData("score is massage + 1")]
    [InlineData("evaluate itself")]
    public void A_0_1_program_is_told_which_version_a_value_needs(string logic) =>
        Assert.Equal(["RL9002"], Analyze(logic, "0.1.0").Diagnostics.Select(d => d.Code));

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
    [InlineData("\"\\(", "score", ")\"", " as Text")]
    public void No_value_can_use_up_the_stack(string before, string value, string after, string end = "")
    {
        string Repeat(int count) =>
            $"evaluate {string.Concat(Enumerable.Repeat(before, count))}{value}{string.Concat(Enumerable.Repeat(after, count))}{end}";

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
    [InlineData("\"7\" to Score", "RL2020", "A String can't be converted to 'Score'; only a number or a Bool can be converted, and only to text.")]
    [InlineData("segment to Text", "RL2020", "The context 'Segment' can't be converted to 'Text'; only a number or a Bool can be converted, and only to text.")]
    [InlineData("score to Segment", "RL2010", "'Segment' has no primary value, so nothing can be converted to it.")]
    [InlineData("score to text", "RL2008", "No context or record named 'text' is declared; did you mean 'Text'?")]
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

    // ---- L017: text with values ----

    [Theory]
    [InlineData(@"""Total: \(score)!""", "text (literal String \"Total: \", convert : String (read itself : Num (input score : Score)), literal String \"!\")")]
    [InlineData(@"""\(text)""", "text (read itself : String (input text : Text))")]
    [InlineData(@"""\(visitor(first name)), \(visitor(visits) + 1)""",
        "text (read first name : String (input visitor : Visitor), literal String \", \", convert : String (operator add : Num (read visits : Num (input visitor : Visitor), literal Num 1)))")]
    [InlineData(@"""a\(""b\(1)"")""", "text (literal String \"a\", text (literal String \"b\", convert : String (literal Num 1)))")]
    [InlineData(@"(""a"" + ""b"")", "operator join : String (literal String \"a\", literal String \"b\")")]
    [InlineData(@"(""a"" + text + ""\(1)"")",
        "operator join : String (operator join : String (literal String \"a\", read itself : String (input text : Text)), text (convert : String (literal Num 1)))")]
    public void Makes_text(string value, string expected) => AssertBinds($"evaluate {value} as Text", $"evaluate (as Text ({expected}))");

    [Fact]
    public void Joining_to_a_context_gives_one_of_its_type() =>
        AssertBinds("evaluate label + score to String",
            "evaluate (operator join : Label (input label : Label, convert : String (read itself : Num (input score : Score))))");

    [Theory]
    [InlineData(@"""\()""", "RL1009")]
    [InlineData(@"""\(1 2)""", "RL1001")]
    [InlineData(@"""\(score""", "RL1001")]
    [InlineData(@"""\(1 ""a"" 2) \(3 4)""", "RL1001", "RL1001")]
    [InlineData(@"""\(massage)""", "RL2014")]
    [InlineData(@"""\(segment(middle))""", "RL2017")]
    [InlineData(@"(""a"" - ""b"")", "RL2018", "RL2018")]
    [InlineData(@"(""a"" + massage)", "RL2014")]
    public void Reports_mistakes_in_text(string value, params string[] codes) => AssertReports($"evaluate {value} as Text", codes);

    [Theory]
    [InlineData(@"evaluate ""\(score")]
    [InlineData(@"evaluate ""\(")]
    [InlineData(@"evaluate ""\(1 2 ")]
    [InlineData(@"evaluate ""\(score) as Text")]
    [InlineData(@"evaluate ""\(""\(score as Text")]
    public void A_string_with_values_that_is_not_closed_is_one_mistake(string logic) => AssertReports(logic, "RL0002");

    [Fact]
    public void Explains_mistakes_in_text()
    {
        AssertMessage(@"evaluate ""\(visitor)"" as Text", "RL2010",
            "'Visitor' has no primary value, so it can't be put in a string; name one of its data instead, such as 'visitor(first name)'.");
        AssertMessage(@"evaluate ""\(nested)"" as Text", "RL2018",
            "Only text, numbers and Bools can be put in a string, but this is the context 'Nested', whose primary value is the record 'Points'.");
        AssertMessage(@"evaluate (""Total: "" + 5) as Text", "RL2018",
            "'+' joins text with text, but its right side is a Num; use 'to String' to convert it.");
        AssertMessage("evaluate score + text", "RL2018",
            "'+' joins text with text, but its left side is the context 'Score', whose primary value is a Num; use 'to String' to convert it.");
        AssertMessage("evaluate visitor + text", "RL2010",
            "'Visitor' has no primary value, so '+' can't be used with it; name one of its data instead, such as 'visitor(first name)'.");
    }

    [Theory]
    [InlineData(@"A :: a String : context text[""Hi \(name)""].")]
    [InlineData(@"A :: a String : context text[""\(].")]
    public void A_stand_in_cannot_have_values_in_it(string source)
    {
        var codes = RedeAnalyzer.Analyze(new AnalysisInput { Documents = [SourceText.From(source)] }).Diagnostics.Select(d => d.Code);

        Assert.Equal("RL1013", codes.Last());
        Assert.True(codes.Count() == 1 || codes.First() == "RL0002");
    }

    [Fact]
    public void Serializes_text()
    {
        var json = JsonSerializer.Serialize(
            ContractMapper.ToDto(Analyze(@"evaluate ""a\(1)"" as Text").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"kind\":\"text\",\"parts\":[{\"kind\":\"literal\"", json);
    }

    // ---- L015: changing data ----

    [Theory]
    [InlineData("score is 5", "change (read itself : Num (input score : Score), literal Num 5)")]
    [InlineData("score is score + 1",
        "change (read itself : Num (input score : Score), read itself : Num (operator add : Score (input score : Score, literal Num 1)))")]
    [InlineData("score is itself + 1",
        "change (read itself : Num (input score : Score), operator add : Num (read itself : Num (input score : Score), literal Num 1))")]
    [InlineData("score is bonus", "change (read itself : Num (input score : Score), read itself : Num (input bonus : Bonus))")]
    [InlineData("segment(start)(x) is itself",
        "change (read x : Num (read start : Point (input segment : Segment)), read x : Num (read start : Point (input segment : Segment)))")]
    [InlineData("segment(start) is segment(finish)",
        "change (read start : Point (input segment : Segment), read finish : Point (input segment : Segment))")]
    [InlineData("segment(start)(x, y) is {1, 2}",
        "change (read x : Num (read start : Point (input segment : Segment)), literal Num 1, read y : Num (read start : Point (input segment : Segment)), literal Num 2)")]
    [InlineData("nested is 5 as Points", "change (read itself : Points (input nested : Nested), as Points (literal Num 5))")]
    [InlineData("text is \"is \\(score)\"",
        "change (read itself : String (input text : Text), text (literal String \"is \", convert : String (read itself : Num (input score : Score))))")]
    [InlineData("score is 1, evaluate score", "change (read itself : Num (input score : Score), literal Num 1); evaluate (input score : Score)")]
    public void Changes_data(string logic, string expected) => AssertBinds(logic, expected);

    [Theory]
    [InlineData("score is \"five\"", "RL2011", "A String can't be used as 'score', which is a Num.")]
    [InlineData("text is score", "RL2011", "The context 'Score' can't be used as 'text', which is a String; use 'to String' to convert it.")]
    [InlineData("segment(start)(x) is text", "RL2011", "The context 'Text' can't be used as 'segment(start)(x)', which is a Num.")]
    [InlineData("nested is 5", "RL2011", "A Num can't be used as 'nested', which is the record 'Points'; use 'as Points'.")]
    [InlineData("visitor is 5", "RL2010",
        "'Visitor' has no primary value, so it can't get a new one; name one of its data instead, such as 'visitor(first name)'.")]
    [InlineData("segment(start)(x, y) is {1}", "RL2023",
        "Every name needs one value, and '{ }' goes around them only if there are several, but here are 2 name(s) and 1 value(s).")]
    [InlineData("segment(start)(x, y) is 1", "RL2023",
        "Every name needs one value, and '{ }' goes around them only if there are several, but here are 2 name(s) and 1 value(s).")]
    [InlineData("score is {1}", "RL2023",
        "Every name needs one value, and '{ }' goes around them only if there are several, but here are 1 name(s) and 1 value(s).")]
    [InlineData("segment(start)(x, x) is {1, 2}", "RL2005", "'x' is named more than once in 'segment(start)'.")]
    [InlineData("segment(start)(x, z) is {1, 2}", "RL2017", "The record 'Point' has no data called 'z'; it has 'x', 'y'.")]
    [InlineData("score + 1 is 5", "RL1016", "Expected a name before 'is', with its details if needed, such as 'order(total)'; nothing else can be changed.")]
    [InlineData("5 is 5", "RL1016", "Expected a name before 'is', with its details if needed, such as 'order(total)'; nothing else can be changed.")]
    [InlineData("(score) is 5", "RL1016", "Expected a name before 'is', with its details if needed, such as 'order(total)'; nothing else can be changed.")]
    [InlineData("score is", "RL1009", "Expected a value (such as a string, a number or an input context) but found '.'.")]
    [InlineData("is 5", "RL1008", "Expected a statement ('evaluate', or a name and 'is') but found the keyword 'is'.")]
    [InlineData("score", "RL1008", "Expected a statement ('evaluate', or a name and 'is') but found 'score'.")]
    [InlineData("evaluate segment(start, finish) as Text", "RL1001", "Expected ')' but found ','.")]
    public void Explains_mistakes_in_changing_data(string logic, string code, string message) => AssertMessage(logic, code, message);

    [Theory]
    [InlineData("evaluate itself as Score")]
    [InlineData("segment(start)(x, y) is {itself, 1}")]
    public void Itself_is_a_value_only_where_one_name_is_changed(string logic) => AssertReports(logic, "RL2024");

    [Fact]
    public void Serializes_changes()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(Analyze("score is 5").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"kind\":\"change\",\"changes\":[{\"target\":{\"kind\":\"read\"", json);
    }

    // ---- L016: new instances and named values ----

    [Theory]
    [InlineData("evaluate Score", "evaluate (new Score)")]
    [InlineData("evaluate Score []", "evaluate (new Score)")]
    [InlineData("evaluate Score [7]", "evaluate (new Score (itself (literal Num 7)))")]
    [InlineData("evaluate Score [score + 1]",
        "evaluate (new Score (itself (read itself : Num (operator add : Score (input score : Score, literal Num 1)))))")]
    [InlineData("evaluate Visitor [visits[2]]", "evaluate (new Visitor (visits (literal Num 2)))")]
    [InlineData("evaluate Segment [finish[Point [y[2], x[1]]]]",
        "evaluate (new Segment (finish (new Point (y (literal Num 2), x (literal Num 1)))))")]
    [InlineData("evaluate Num to Text", "evaluate (as Text (convert : String (literal Num 0)))")]
    [InlineData("evaluate String as Text", "evaluate (as Text (literal String \"\"))")]
    public void Makes_instances(string logic, string expected) => AssertBinds(logic, expected);

    [Theory]
    [InlineData("total is 5, evaluate total as Score", "name total (literal Num 5); evaluate (as Score (named total : Num))")]
    [InlineData("total is 5, total is itself + 1, evaluate total as Score",
        "name total (literal Num 5); change (named total : Num, operator add : Num (named total : Num, literal Num 1)); evaluate (as Score (named total : Num))")]
    [InlineData("other is score, other is 5",
        "name other (input score : Score); change (read itself : Num (named other : Score), literal Num 5)")]
    [InlineData("start is segment(start), start(x) is 5, evaluate start(x) as Score",
        "name start (read start : Point (input segment : Segment)); change (read x : Num (named start : Point), literal Num 5); evaluate (as Score (read x : Num (named start : Point)))")]
    [InlineData("evaluate other is Score [3], evaluate other",
        "name other (new Score (itself (literal Num 3))); evaluate (named other : Score); evaluate (named other : Score)")]
    public void Names_values(string logic, string expected) => AssertBinds(logic, expected);

    [Theory]
    [InlineData("evaluate total as Score, total is 5", "RL2014", "'total' isn't an input context of 'Try', a name given earlier in its logic, or a type.")]
    [InlineData("total is total + 1", "RL2014", "'total' isn't an input context of 'Try', a name given earlier in its logic, or a type.")]
    [InlineData("total is 5, total is \"five\", evaluate total as Score", "RL2011", "A String can't be used as 'total', which is a Num.")]
    [InlineData("Score is 5", "RL2025", "'Score' is already the name of a type, so it can't name a value.")]
    [InlineData("Num is 5", "RL2025", "'Num' is already the name of a type, so it can't name a value.")]
    [InlineData("Try is 5", "RL2025", "'Try' is already the name of an operation, so it can't name a value.")]
    [InlineData("Int is 5", "RL2025", "'Int' is already the name of a later number type, so it can't name a value.")]
    [InlineData("Visitor(visits) is 5", "RL2009", "'Visitor' is a type, but a value that the operation has is required here.")]
    [InlineData("total is {5}", "RL2023",
        "Every name needs one value, and '{ }' goes around them only if there are several, but here are 1 name(s) and 1 value(s).")]
    [InlineData("evaluate score is Score", "RL2029",
        "'score' is already a name in 'Try', so 'evaluate' can't give it again; change it in a statement of its own, and then evaluate it.")]
    [InlineData("evaluate visitor(visits) is 5", "RL1016", "Expected a name before 'is', with its details if needed, such as 'order(total)'; nothing else can be changed.")]
    [InlineData("evaluate total is 5", "RL2012", "Only contexts can be evaluated, but this is a Num; use 'as' to treat a value as a context.")]
    [InlineData("evaluate Visitor [weight[3]]", "RL2017", "The context 'Visitor' has no data called 'weight'; it has 'first name', 'visits'.")]
    [InlineData("evaluate Visitor [visits[3], visits[4]]", "RL2026", "'visits' is given more than once.")]
    [InlineData("evaluate Visitor [visits[]]", "RL2023",
        "Every name needs one value, and '{ }' goes around them only if there are several, but here are 1 name(s) and 0 value(s).")]
    [InlineData("evaluate Visitor [visits[\"a\"]]", "RL2011", "A String can't be used as 'visits', which is a Num.")]
    [InlineData("evaluate Visitor [3]", "RL2010", "'Visitor' has no primary value, so its data must be named, as in 'Visitor [first name[…]]'.")]
    [InlineData("evaluate Score [\"a\"]", "RL2011", "A String can't be used as 'Score', whose primary value is a Num.")]
    [InlineData("evaluate Score [1, 2]", "RL2027",
        "Only the first value can go without a name, since it is the primary value; name the others, as in 'Order [5, price[3]]'.")]
    [InlineData("evaluate score [1]", "RL2009", "'score' is a value, but a type is required here.")]
    [InlineData("evaluate Other [1]", "RL2014", "'Other' isn't an input context of 'Try', a name given earlier in its logic, or a type.")]
    [InlineData("evaluate Num [1] as Score", "RL2010", "'Num' has no primary value, so it takes nothing in '[ ]'; write the value by itself.")]
    public void Explains_mistakes_in_instances_and_names(string logic, string code, string message) => AssertMessage(logic, code, message);

    [Theory]
    [InlineData("total is 5")]
    [InlineData("total is 5, total is itself + 1")]
    [InlineData("start is segment(start), start(x) is 5")]
    public void An_unused_name_is_a_warning(string logic)
    {
        var result = Analyze(logic);

        var warning = Assert.Single(result.Diagnostics);
        Assert.Equal("RL2028", warning.Code);
        Assert.False(result.HasErrors);
        Assert.True(result.Program.IsComplete);
    }

    [Fact]
    public void Serializes_names_and_instances()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(Analyze("evaluate other is Score [3]").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"kind\":\"name\",\"name\":\"other\",\"value\":{\"kind\":\"new\",\"data\":[{\"name\":\"itself\",\"value\":{\"kind\":\"literal\"", json);
        Assert.Contains("\"target\":{\"kind\":\"named\",\"name\":\"other\",\"type\":\"$app:Score\"", json);
    }

    // ---- L010: conditions ----

    [Theory]
    [InlineData("when score > 0", "when greater (read itself : Num (input score : Score), literal Num 0)")]
    [InlineData("when score < 0", "when less (read itself : Num (input score : Score), literal Num 0)")]
    [InlineData("when 0 <= score, when 5 >= score",
        "when less or equal (literal Num 0, read itself : Num (input score : Score)); when greater or equal (literal Num 5, read itself : Num (input score : Score))")]
    [InlineData("when not score % 2 = 0",
        "when not equal (read itself : Num (operator remainder : Score (input score : Score, literal Num 2)), literal Num 0)")]
    [InlineData("when text = \"yes\"", "when equal (read itself : String (input text : Text), literal String \"yes\")")]
    [InlineData("when segment(start)(x) = segment(finish)(x)",
        "when equal (read x : Num (read start : Point (input segment : Segment)), read x : Num (read finish : Point (input segment : Segment)))")]
    public void Compares(string qualifications, string expected)
    {
        var result = AnalyzeCondition(qualifications);
        Assert.Empty(result.Diagnostics);

        var printed = IrPrinter.Print(result.Program).ReplaceLineEndings("\n");
        Assert.Equal(expected, Fold(printed[printed.IndexOf("    when", StringComparison.Ordinal)..]));
    }

    [Theory]
    [InlineData("when score", "RL1014", "The context 'Score' isn't a condition by itself; compare it with '=', '<', '>', '<=' or '>='.")]
    [InlineData("when not score + 1", "RL1014", "The context 'Score' isn't a condition by itself; compare it with '=', '<', '>', '<=' or '>='.")]
    [InlineData("when score is 0", "RL1014", "'is' isn't a condition by itself; compare it with '=', '<', '>', '<=' or '>='.")]
    [InlineData("when 0 < score < 5", "RL1015", "Only two values can be compared at a time; compare the rest separately, as in 'when 0 < count, when count < 5'.")]
    [InlineData("when", "RL1007", "Expected 'initialized' or a condition (such as 'count > 0') after 'when' but found '.'.")]
    [InlineData("when > 0", "RL1007", "Expected 'initialized' or a condition (such as 'count > 0') after 'when' but found '>'.")]
    [InlineData("when not", "RL1009", "Expected a value (such as a string, a number or an input context) but found '.'.")]
    [InlineData("when score >", "RL1009", "Expected a value (such as a string, a number or an input context) but found '.'.")]
    [InlineData("when score > 0, score < 5", "RL1006", "Expected a qualification (such as 'when initialized'), '?' or '.' but found 'score'.")]
    [InlineData("when score = \"0\"", "RL2022", "'=' can't compare the context 'Score' with a String; both must be numbers, or both text.")]
    [InlineData("when text < \"b\"", "RL2022", "'<' can't compare the context 'Text' with a String; text can only be compared with '='.")]
    [InlineData("when segment = 1", "RL2010", "'Segment' has no primary value, so it can't be compared.")]
    [InlineData("when segment(start) = 1", "RL2010", "'Point' has no primary value, so it can't be compared.")]
    [InlineData("when other = 1", "RL2014", "'other' isn't an input context of 'Try', a name given earlier in its logic, or a type.")]
    [InlineData("when score / 0 = 1", "RL2019", "This always divides by zero.")]
    public void Explains_mistakes_in_conditions(string qualifications, string code, string message)
    {
        var diagnostic = Assert.Single(AnalyzeCondition(qualifications).Diagnostics);
        Assert.Equal((code, message), (diagnostic.Code, diagnostic.Message));
    }

    [Theory]
    [InlineData("when score > 0")]
    [InlineData("when not score = 0")]
    [InlineData("when the score is even")]
    [InlineData("when 0 < score < 5")]
    public void A_0_1_program_is_told_which_version_a_condition_needs(string qualifications) =>
        Assert.Equal(["RL9002"], AnalyzeCondition(qualifications, "0.1.0").Diagnostics.Select(d => d.Code));

    [Fact]
    public void A_condition_needs_contexts_or_a_start()
    {
        string[] Codes(string qualifications) =>
            [.. RedeAnalyzer.Analyze(new AnalysisInput { Documents = [SourceText.From($"Try :: operation {qualifications}.")] }).Diagnostics.Select(d => d.Code)];

        Assert.Equal(["RL1011"], Codes("when 1 = 1"));
        Assert.Equal([], Codes("when initialized, when 1 = 1"));
    }

    [Fact]
    public void Serializes_conditions()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(AnalyzeCondition("when not score >= 1").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"qualifications\":[{\"kind\":\"condition\",\"negated\":true,\"comparison\":\"greaterOrEqual\",\"left\":{\"kind\":\"read\"", json);
    }

    [Fact]
    public void Serializes_reads()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(Analyze("evaluate segment(start)(x) as Score").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"value\":{\"kind\":\"read\",\"value\":{\"kind\":\"read\",\"value\":{\"kind\":\"input\"", json);
        Assert.Contains("\"name\":\"start\",\"type\":\"$app:Point\"", json);
    }
}
