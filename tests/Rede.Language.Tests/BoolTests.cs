using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>The type <c>Bool</c> and what gives one (L022, L023), in the logic and the conditions of an operation.</summary>
public class BoolTests
{
    private const string Declarations = """
        Text :: a String : context.
        Score :: a Num : context.
        Running :: a Bool : context.
        Flags :: Bool, Bool : record x, y[True].

        """;

    private static AnalysisResult Analyze(string source, string version = "0.3.0", string? capability = null) =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From(source, "main.rede")],
            Capabilities = capability is null ? [] : [new CapabilityPackage("desk", "1.0.0", [SourceText.From(capability, "desk.rede")]) { LanguageVersion = "0.2.0" }],
            Options = new AnalysisOptions { LanguageVersion = version },
        });

    private static string Try(string logic) => $"{Declarations}Try :: Text, Score, Running : operation <text, score, running>? {logic}.";

    private static string Json(AnalysisResult result) => JsonSerializer.Serialize(ContractMapper.ToDto(result.Program), RedeJson.Compact.IrProgramDto);

    [Theory]
    [InlineData("running is True")]
    [InlineData("running is Flags(y)")]
    [InlineData("score is 1, x is running, evaluate x to Text")]
    [InlineData("evaluate \"\\(False)\" as Text")]
    [InlineData("evaluate (True) as Running")]
    [InlineData("x is Flags [x[running]], evaluate x(x) as Running")]
    [InlineData("running is 1", "RL2011")]
    [InlineData("score is running", "RL2011")]
    [InlineData("text is running", "RL2011")]
    [InlineData("text is \"\" + running", "RL2018")]
    [InlineData("running is TRUE", "RL2014")]
    [InlineData("running is True(x)", "RL2017")]
    [InlineData("True is running", "RL1016")]
    [InlineData("evaluate Flags to Text", "RL2020")]
    public void Binds_bools(string logic, params string[] codes) => Assert.Equal(codes, Analyze(Try(logic)).Diagnostics.Select(d => d.Code));

    /// <summary>The value as <see cref="IrPrinter"/> writes it, on one line and with parentheses.</summary>
    private static string Bound(string value)
    {
        var result = Analyze($"{Declarations}Try :: Text, Score, Running : operation <text, score, running>? x is {value}, evaluate x as Running.");
        Assert.Empty(result.Diagnostics);
        return Written(Assert.IsType<IrNaming>(Assert.Single(result.Program.Operations).Body[0]).Value);
    }

    private static string Written(IrExpression value) => value switch
    {
        IrLogic logic => $"({Written(logic.Left)} {(logic.IsOr ? "or" : "and")} {Written(logic.Right)})",
        IrNot not => $"not {Written(not.Value)}",
        IrComparison comparison => $"({Written(comparison.Left)} {comparison.Comparison} {Written(comparison.Right)})",
        IrLiteral literal => literal.Value.ToString()!,
        IrRead read => Written(read.Value),
        IrInput input => input.Name,
        IrOperator operation => $"({Written(operation.Left)} {operation.Operator} {Written(operation.Right)})",
        _ => value.ToString(),
    };

    [Theory]
    [InlineData("score > 1", "(score Greater 1)")]
    [InlineData("text = \"a\" + \"b\"", "(text Equal (a Join b))")]
    [InlineData("running = score >= 1", null)]
    [InlineData("running = (score >= 1)", "(running Equal (score GreaterOrEqual 1))")]
    [InlineData("not score = 1 && running", "(not (score Equal 1) and running)")]
    [InlineData("not (score = 1 && running)", "not ((score Equal 1) and running)")]
    [InlineData("running || running && False || True", "((running or (running and False)) or True)")]
    [InlineData("running && not running && True", "((running and not running) and True)")]
    public void Operators_apply_in_order(string value, string? expected)
    {
        if (expected is null)
        {
            Assert.Equal(["RL1015"], Analyze(Try($"x is {value}, evaluate x to Text")).Diagnostics.Select(d => d.Code));
            return;
        }

        Assert.Equal(expected, Bound(value));
    }

    [Theory]
    [InlineData("when running")]
    [InlineData("when not running, when running = False")]
    [InlineData("when score > 0 && running || text = \"a\"")]
    [InlineData("when (score > 0)")]
    [InlineData("when \"\\(score > 0)\" = \"True\"")]
    [InlineData("when Flags(y)")]
    [InlineData("when score", "RL1014")]
    [InlineData("when 1", "RL1014")]
    [InlineData("when not score", "RL2018")]
    [InlineData("when score is 1", "RL1014")]
    [InlineData("when other && running", "RL2014")]
    [InlineData("when running &&", "RL1009")]
    [InlineData("when && running", "RL1007")]
    [InlineData("when not not running", "RL1009")]
    [InlineData("when running & running", "RL2014", "RL0001")]
    [InlineData("when 1 < score < 3 && running", "RL1015")]
    [InlineData("when text && text", "RL2018", "RL2018")]
    [InlineData("when running > False", "RL2022")]
    [InlineData("when score / 0 = 1 || running", "RL2019")]
    public void A_condition_is_a_bool(string qualifications, params string[] codes) =>
        Assert.Equal(codes, AnalyzeCondition(qualifications).Diagnostics.Select(d => d.Code));

    private static AnalysisResult AnalyzeCondition(string qualifications, string version = "0.3.0") =>
        Analyze($"{(version == "0.3.0" ? Declarations : "Text :: a String : context.\nScore :: a Num : context.\nRunning :: a Num : context.\n")}Try :: Text, Score, Running : operation <text, score, running> {qualifications}.", version);

    [Theory]
    [InlineData("when score = 1 || 2", "'||' combines Bools, but its right side is a Num; compare it too, as in '|| score = 2'.")]
    [InlineData("when running && not score > 1 && score", "'&&' combines Bools, but its right side is the context 'Score', whose primary value is a Num; compare it too, as in '&& score > score'.")]
    [InlineData("when running && score", "'&&' combines Bools, but its right side is the context 'Score', whose primary value is a Num.")]
    [InlineData("when not text", "'not' reverses a Bool, but the value after it is the context 'Text', whose primary value is a String.")]
    public void Explains_what_isnt_a_bool(string qualifications, string message) =>
        Assert.Equal(("RL2018", message), Assert.Single(AnalyzeCondition(qualifications).Diagnostics.Select(d => (d.Code, d.Message))));

    [Theory]
    [InlineData("when score > 0 && score < 5", "RL9002")]
    [InlineData("when (score > 0)", "RL9002")]
    [InlineData("when 0 < score < 5", "RL1015")]
    public void A_0_2_program_has_only_single_comparisons(string qualifications, string code) =>
        Assert.Equal([code], AnalyzeCondition(qualifications, "0.2.0").Diagnostics.Select(d => d.Code));

    [Fact]
    public void A_single_comparison_keeps_its_shape_and_others_hold()
    {
        var qualifications = AnalyzeCondition("when not score > 1, when running = True, when running").Program.Operations[0].Qualifications;

        Assert.Equal([typeof(IrCondition), typeof(IrHolds), typeof(IrHolds)], qualifications.Select(q => q.GetType()));
        var json = Json(AnalyzeCondition("when not (score > 1) || running"));
        Assert.Contains("\"qualifications\":[{\"kind\":\"holds\",\"value\":{\"kind\":\"logic\",\"operator\":\"or\",\"left\":{\"kind\":\"not\",\"value\":{\"kind\":\"comparison\",\"comparison\":\"greater\",\"left\":", json);
    }

    [Fact]
    public void A_bool_is_a_literal_in_the_ir()
    {
        var json = Json(Analyze(Try("evaluate True as Running, evaluate False to Text")));

        Assert.Contains("\"kind\":\"literal\",\"value\":\"True\",\"type\":\"Bool\"", json);
        Assert.Contains("\"kind\":\"convert\",\"value\":{\"kind\":\"literal\",\"value\":\"False\",\"type\":\"Bool\"", json);
    }

    [Theory]
    [InlineData("A :: a String : context x[True].", "RL9002")]
    [InlineData("A :: a String : context.\nB :: operation when initialized? evaluate True as A.", "RL9002")]
    [InlineData("A :: a String : context.\nB :: operation when initialized? evaluate true as A.", "RL2014")]
    [InlineData("Bool :: a Num : context.\nTry True :: a Bool : operation <b>? True is 1, evaluate True as Bool.")]
    public void Before_0_3_0_they_are_ordinary_names(string source, params string[] codes) =>
        Assert.Equal(codes, Analyze(source, "0.2.0").Diagnostics.Select(d => d.Code));

    [Fact]
    public void Before_0_3_0_a_description_can_say_Bool() =>
        Assert.Equal("String", Assert.Single(Assert.Single(Analyze("A :: a Bool as a String : context.", "0.2.0").Program.Contexts).Fields).Type.Name);

    [Fact]
    public void What_an_older_capability_calls_Bool_stays_that()
    {
        var result = Analyze("Mine :: a Bool : operation <bool>? evaluate bool, evaluate Bool.", capability: "Bool :: a Num : context.\nGive :: a Bool : operation <bool>.");

        Assert.Empty(result.Diagnostics);
        Assert.All(result.Program.Operations, o => Assert.Equal("desk:Bool", o.Parameters[0].Type.Name));
    }
}
