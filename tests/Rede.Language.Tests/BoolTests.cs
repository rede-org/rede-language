using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>The type <c>Bool</c> and what gives one (L022), in the logic and the conditions of an operation.</summary>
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
