using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>Rules that must hold: <c>always</c> on contexts and <c>verify</c> on operations (L026).</summary>
public class RuleTests
{
    private static AnalysisResult Analyze(string source, string version = "0.3.0", params CapabilityPackage[] capabilities) =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From(source, "main.rede")],
            Capabilities = [.. capabilities],
            Options = new AnalysisOptions { LanguageVersion = version },
        });

    private static string[] Codes(AnalysisResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    [Theory]
    [InlineData("context; always this > 0")]
    [InlineData("context; always True")]
    [InlineData("context; this is so : => this = 1; always this is so; this is fine : => True; always this is fine && not this is so")]
    [InlineData("context; always this is so; this is so : => this = 1")]
    [InlineData("context; always this + 1 is so; this is so : => this = 1")]
    [InlineData("context itself, x[2]; always this(x) > this", "RL2002")]
    [InlineData("context; always this", "RL1014")]
    [InlineData("context; always x > 0", "RL2014")]
    [InlineData("context; always", "RL1009")]
    [InlineData("context; always this > 0, this < 9", "RL1001")]
    [InlineData("record; always this > 0", "RL2048")]
    public void A_context_can_say_what_always_holds(string declaration, params string[] codes) =>
        Assert.Equal(codes, Codes(Analyze($"Score :: a Num : {declaration}.")));

    [Theory]
    [InlineData("<score> verify score > 0")]
    [InlineData("<score> when score > 1, verify score is so, verify True, before all")]
    [InlineData("<score> verify score(itself) > 0", "RL2017")]
    [InlineData("<score> verify score", "RL1014")]
    [InlineData("<score> verify this > 0", "RL2047")]
    [InlineData("<score> verify", "RL1009")]
    [InlineData("<score> verify x > 0", "RL2014")] // named by the logic
    [InlineData("<score> when verify score > 0", "RL1007")]
    public void An_operation_can_say_what_it_verifies(string head, params string[] codes) =>
        Assert.Equal(codes, Codes(Analyze($"Score :: a Num : context; this is so : => this = 1. Try :: a Score : operation {head}? x is score + 1, score is x.")));

    [Fact]
    public void A_rule_does_not_decide_when_an_operation_occurs()
    {
        Assert.Equal(["RL1011"], Codes(Analyze("Try :: operation verify True.")));
        Assert.Empty(Analyze("Try :: operation when initialized, verify True.").Diagnostics);
    }

    [Fact]
    public void Need_language_version_0_3_0()
    {
        Assert.Equal(["RL9002"], Codes(Analyze("Score :: a Num : context; always 1.", "0.2.0")));
        Assert.Equal(["RL9002"], Codes(Analyze("Score :: a Num : context. Try :: a Score : operation <score> verify score.", "0.2.0")));
        Assert.Empty(Analyze("Score :: a Num : context. Always verify :: a Score : operation <always>? always is 1.", "0.2.0").Diagnostics);
    }

    [Fact]
    public void A_child_can_verify_the_contexts_of_its_parent_but_a_default_stands_alone()
    {
        const string Parent = "Score :: a Num : context. Try :: a Score : operation <score>. ";

        Assert.Empty(Analyze($"{Parent} Inner [Try] :: operation verify score > 0.").Diagnostics);
        Assert.Equal(["RL2041"], Codes(Analyze($"{Parent} Inner [Try] :: operation default, verify score > 0.")));
    }

    [Fact]
    public void Rules_are_in_the_exported_program()
    {
        var result = Analyze("Score :: a Num : context; always this > 0. Other :: a Num : context. Try :: a Score : operation <score> verify score > 1.");
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(result.Program), RedeJson.Compact.IrProgramDto);

        Assert.Single(result.Program.Contexts.Single(c => c.Id.Name == "Score").Rules);
        Assert.IsType<IrVerify>(Assert.Single(Assert.Single(result.Program.Operations).Qualifications));
        Assert.Equal(1, json.Split("\"always\":[{\"value\":{\"kind\":\"comparison\"").Length - 1);
        Assert.Equal(1, json.Split("\"always\"").Length - 1);
        Assert.Contains("{\"kind\":\"verify\",\"value\":{\"kind\":\"comparison\"", json, StringComparison.Ordinal);
    }
}
