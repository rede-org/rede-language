using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>How operations relate to each other: their order, whether one depends on another, and which are part of one.</summary>
public class OperationControlTests
{
    private const string Declarations = """
        Score :: a Num : context.
        Text :: a String : context.

        """;

    private static AnalysisResult Analyze(string source, string version = "0.3.0", string? capability = null) =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From(Declarations, "declarations.rede"), SourceText.From(source, "main.rede")],
            Capabilities = capability is null ? [] : [new CapabilityPackage("desk", "1.0.0", [SourceText.From(capability, "desk.rede")])],
            Options = new AnalysisOptions { LanguageVersion = version },
        });

    private static void AssertReports(string source, params string[] codes) => Assert.Equal(codes, Analyze(source).Diagnostics.Select(d => d.Code));

    private static void AssertMessage(string source, string code, string message)
    {
        var diagnostic = Assert.Single(Analyze(source).Diagnostics);
        Assert.Equal((code, message), (diagnostic.Code, diagnostic.Message));
    }

    private static IrOperation Operation(AnalysisResult result, string name) => result.Program.Operations.Single(o => o.Id.Name == name);

    private static string Json(AnalysisResult result) => JsonSerializer.Serialize(ContractMapper.ToDto(result.Program), RedeJson.Compact.IrProgramDto);

    /// <summary>Operations called A, B and so on that require a Score, each with these qualifications.</summary>
    private static string Operations(params string[] qualifications) =>
        string.Join("\n", qualifications.Select((q, i) => $"{(char)('A' + i)} :: a Score : operation <score> {q}."));

    // ---- L005: order ----

    [Theory]
    [InlineData("before B, after C", "", "")]
    [InlineData("before B, before B", "after A", "")]              // said twice
    [InlineData("before all", "before all, before C", "after all")]
    [InlineData("after all", "after all", "before A")]
    [InlineData("before C", "after A", "after B, after A")]
    public void Orders_that_agree_are_fine(params string[] qualifications) => AssertReports(Operations(qualifications));

    [Theory]
    [InlineData("before B", "before A")]
    [InlineData("before B", "before C", "before A")]
    [InlineData("after B", "", "before A, after A")]
    [InlineData("before A")]
    public void Each_loop_is_reported_once(params string[] qualifications) => AssertReports(Operations(qualifications), "RL2031");

    [Fact]
    public void A_loop_names_every_operation_in_it() => AssertMessage(Operations("before B", "before C", "before A", "after A"),
        "RL2031", "These orders contradict each other: 'A' comes before 'B', which comes before 'C', which comes before 'A'.");

    [Theory]
    [InlineData("after all", "after A", "'B' can't come after 'A', which is 'after all'; if it can share that place, write 'after all' here too.")]
    [InlineData("after all, before B", "", "'B' can't come after 'A', which is 'after all'.")]
    [InlineData("after all", "after all, after A", "'B' can't come after 'A', which is 'after all'.")]
    [InlineData("before all", "before A", "'B' can't come before 'A', which is 'before all'; if it can share that place, write 'before all' here too.")]
    [InlineData("after all", "before all, after A", "'B' can't come after 'A', which is 'after all'.")]
    public void Nothing_comes_beyond_an_end(string a, string b, string message) => AssertMessage(Operations(a, b), "RL2032", message);

    [Theory]
    [InlineData("A :: a Score : operation <s> after B.\nB :: a Text : operation <t>.")]
    [InlineData("A :: a Score : operation <s> after B.\nB :: a Score : operation <s> when initialized.")]
    [InlineData("A :: a Score : operation <s> after B.\nB :: a Score and a Text : operation <s, t>.")]
    public void Operations_that_never_occur_together_have_no_order(string source) =>
        AssertMessage(source, "RL2030", "'A' can't refer to 'B', since they never occur for the same reason.");

    [Theory]
    [InlineData("A :: a Score and a Text : operation <s, t> after B.\nB :: a Text with a Score : operation <t, s>.")]
    [InlineData("A :: a Score : operation <s> when initialized, after B.\nB :: operation when initialized.")]
    public void What_operations_occur_for_decides_what_has_an_order(string source) => AssertReports(source);

    [Theory]
    [InlineData("A :: a Scroe : operation <s> after B.\nB :: a Score : operation <s>.", "RL2002")]
    [InlineData("A :: a Score : operation <s> after B.\nB :: operation.", "RL1011")]
    [InlineData("A :: a Score : operation <s> after.\nB :: a Score : operation <s>.", "RL1010")]
    [InlineData("A :: a Score : operation <s> after\nB :: a Score : operation <s>.", "RL1010")]
    [InlineData("A :: a Score : operation <s>, after all.", "RL1006")]
    [InlineData("A :: a Score : operation <s> when after all.", "RL1007")]
    public void One_mistake_is_reported_once(string source, string code) => AssertReports(source, code);

    [Fact]
    public void A_capabilitys_operation_can_have_an_order()
    {
        const string capability = "Reply :: a String : context.\nSay :: a Reply : operation <reply> after all.";

        Assert.Empty(Analyze("Log :: a Reply : operation <reply> before Say.", capability: capability).Diagnostics);
        var diagnostic = Assert.Single(Analyze("Log :: a Reply : operation <reply> after Say.", capability: capability).Diagnostics);
        Assert.Equal(("RL2032", "main.rede"), (diagnostic.Code, diagnostic.Location!.Path));
    }

    [Theory]
    [InlineData("before B")]
    [InlineData("after all")]
    [InlineData("when score > 0, after B")]
    public void An_older_program_is_told_which_version_an_order_needs(string qualifications)
    {
        var diagnostic = Assert.Single(Analyze(Operations(qualifications, ""), "0.2.0").Diagnostics);
        Assert.Equal("RL9002", diagnostic.Code);
        Assert.EndsWith("requires language version 0.3.0 or later.", diagnostic.Message);
    }

    [Fact]
    public void Serializes_orders()
    {
        var result = Analyze(Operations("before B, after all", ""));

        Assert.Equal(["$app:Score", "$app:B"], Operation(result, "A").DependsOn.Select(d => d.ToString()));
        var json = Json(result);
        Assert.Contains("\"ordering\":[{\"relation\":\"before\",\"operation\":\"$app:B\",\"location\":", json);
        Assert.Contains("{\"relation\":\"afterAll\",\"location\":", json);
    }

    // ---- L019: with and without ----

    [Theory]
    [InlineData("", "with A, after A", "without A")]
    [InlineData("before C", "with A, without C", "")]
    [InlineData("", "with A, with A, after all", "with A")]
    public void Dependences_that_agree_are_fine(params string[] qualifications) => AssertReports(Operations(qualifications));

    [Theory]
    [InlineData("RL2031", "without B", "without A")]
    [InlineData("RL2031", "with B, before B", "")]
    [InlineData("RL2031", "with A")]
    [InlineData("RL2032", "after all", "without A")]
    [InlineData("RL2034", "with B, without B", "")]
    [InlineData("RL1010", "with all", "")]
    [InlineData("RL1010", "with", "")]
    [InlineData("RL2008", "without X", "")]
    [InlineData("RL2009", "without Text", "")]
    public void Reports_dependences_that_cant_hold(string code, params string[] qualifications) => AssertReports(Operations(qualifications), code);

    [Fact]
    public void A_dependence_isnt_a_reason_to_occur() => AssertReports("A :: operation with B.\nB :: operation when initialized.", "RL1011");

    [Theory]
    [InlineData("with B")]
    [InlineData("when score > 0, without B")]
    public void An_older_program_is_told_which_version_a_dependence_needs(string qualifications) =>
        Assert.Equal(["RL9002"], Analyze(Operations(qualifications, ""), "0.2.0").Diagnostics.Select(d => d.Code));

    [Fact]
    public void Serializes_dependences()
    {
        var json = Json(Analyze(Operations("with B, without C", "", "")));

        Assert.Contains("\"qualifications\":[{\"kind\":\"with\",\"operation\":\"$app:B\",", json);
        Assert.Contains("{\"kind\":\"without\",\"operation\":\"$app:C\",", json);
    }

    // ---- L020: hierarchies ----

    private const string Parent = "P :: a Score : operation <score>.\n";

    [Theory]
    [InlineData("C [P] :: operation.")]
    [InlineData("C [P] :: operation?\n evaluate score.")]
    [InlineData("C [P] :: for a Num of the Score : operation when score > 0.")]
    [InlineData("C [P] :: operation.\nD [C] :: operation when score > 0? score is 1.")]
    [InlineData("D [C] :: operation when score > 0.\nC [P] :: operation.")]
    [InlineData("C [P] :: operation after all.\nD [P] :: operation before C.\nE :: a Score : operation <s> after P.")]
    [InlineData("C [P] :: operation?\n evaluate score\nD [P] :: operation.", "RL1001")]                     // a missing '.'
    [InlineData("C [P] :: operation\nD [P] :: operation.", "RL1001")]
    [InlineData("C [P] :: no colon\nD [P] :: operation.", "RL1001")]
    [InlineData("C [P] :: no colon, or [brackets]\nP2 :: a Score : operation <s>.", "RL1001")]
    [InlineData("C\n[P] :: operation.", "RL2002", "RL1001", "RL1005")]                                       // a head is on one line
    [InlineData("C [P :: operation.", "RL1001")]
    [InlineData("C [P, P] :: operation? evaluate score.", "RL2038")]
    [InlineData("C [Q] :: operation? evaluate score, x is 1.", "RL2008")]                                    // its contexts aren't known
    [InlineData("C [Q] :: operation after P.", "RL2008")]
    [InlineData("C [C] :: operation.", "RL2037")]
    [InlineData("C [D] :: operation.\nD [E] :: operation.\nE [D] :: operation.", "RL2037")]
    [InlineData("C [P] :: a Score : operation <other> when other > score.", "RL2036")]
    [InlineData("C [P] :: a Score : operation <a, b>.", "RL2002", "RL2036")]
    [InlineData("C [P] :: operation when initialized.", "RL2036")]
    [InlineData("C [P] :: record.", "RL2035")]
    [InlineData("C [P] :: operation.\nD [C] :: operation after P.", "RL2030")]
    [InlineData("C [P] :: operation.\nD [C] :: operation.\nE [P] :: operation after D.", "RL2030")]
    [InlineData("C [P] :: operation without P.", "RL2030")]
    [InlineData("A :: a Score : operation <score>? x is 1, evaluate x as Score.\nC [A] :: operation when x > 0.", "RL2014")]
    public void Children_belong_to_their_parent(string source, params string[] codes) => AssertReports(Parent + source, codes);

    [Fact]
    public void A_grandchild_has_the_contexts_of_the_first()
    {
        var result = Analyze(Parent + "D [C] :: operation when score > 0.\nC [P] :: operation.");

        var child = Operation(result, "D");
        Assert.Empty(child.Parameters);
        Assert.Equal("$app:C", Assert.IsType<IrChildOf>(child.Qualifications[0]).Parent.ToString());
        Assert.IsType<IrInput>(Assert.IsType<IrRead>(Assert.IsType<IrCondition>(child.Qualifications[1]).Left).Value);
        Assert.Contains("\"qualifications\":[{\"kind\":\"childOf\",\"operation\":\"$app:C\",\"location\":", Json(result));
    }

    [Fact]
    public void A_capabilitys_operation_that_it_gives_children_isnt_external()
    {
        const string capability = "Reply :: a String : context.\nGroup :: a Reply : operation <reply>.\nSay [Group] :: operation.\nLog :: a Reply : operation <reply>.";

        var result = Analyze("Count [Log] :: operation? evaluate reply.", capability: capability);

        Assert.Empty(result.Diagnostics);
        Assert.Equal([("Group", false), ("Say", true), ("Log", true), ("Count", false)], result.Program.Operations.Select(o => (o.Id.Name, o.IsExternal)));
    }

    [Fact]
    public void An_older_program_is_told_which_version_a_parent_needs() =>
        Assert.Equal(["RL9002"], Analyze(Parent + "C [P] :: operation when score > 0? evaluate score.", "0.2.0").Diagnostics.Select(d => d.Code));

    [Fact]
    public void Deep_hierarchies_are_analyzed()
    {
        var source = string.Concat(Enumerable.Range(1, 5000).Reverse().Select(i => $"C{i} [C{i - 1}] :: operation.\n"));

        Assert.Empty(Analyze("C0 :: a Score : operation <score>.\n" + source).Diagnostics);
    }

    // ---- L021: default ----

    [Theory]
    [InlineData("C [P] :: operation default.")]
    [InlineData("C [P] :: operation default? evaluate score.\nD [P] :: operation after all.\nE [C] :: operation default.")]
    [InlineData("C [P] :: operation when default.", "RL1017")]
    [InlineData("C :: operation default.", "RL2039")]
    [InlineData("C :: a Score : operation <score> default.", "RL2039")]
    [InlineData("C [Q] :: operation default.", "RL2008")]
    [InlineData("C [P] :: operation default.\nD [P] :: operation default.", "RL2040")]
    [InlineData("C [P] :: operation default, when score > 0, after P.", "RL2041")]
    [InlineData("C [P] :: operation before all, default.", "RL2041")]
    [InlineData("C [P] :: operation default, default.", "RL2041")]
    [InlineData("C [P] :: operation default.\nD [P] :: operation before C.", "RL2030")]
    [InlineData("C [P] :: operation default.\nD [P] :: operation without C.", "RL2030")]
    [InlineData("C [P] :: operation default when score > 0.", "RL1006")]
    public void A_default_is_one_child_that_stands_alone(string source, params string[] codes) => AssertReports(Parent + source, codes);

    [Fact]
    public void A_program_cant_add_a_second_default_to_a_capabilitys_operation()
    {
        const string capability = "Reply :: a String : context.\nGroup :: a Reply : operation <reply>.\nSay [Group] :: operation default.";

        var diagnostic = Assert.Single(Analyze("Count [Group] :: operation default.", capability: capability).Diagnostics);

        Assert.Equal("RL2040", diagnostic.Code);
        Assert.StartsWith("'Group' can have only one default child, which is 'Say' (at ", diagnostic.Message);
        Assert.EndsWith("main.rede", diagnostic.Location!.Source.Path);
    }

    [Fact]
    public void A_default_is_a_qualification()
    {
        var result = Analyze(Parent + "C [P] :: operation default.");

        Assert.IsType<IrDefault>(Operation(result, "C").Qualifications[1]);
        Assert.Contains(",{\"kind\":\"default\",\"location\":", Json(result));
    }

    [Fact]
    public void An_older_program_is_told_which_version_a_default_needs() =>
        Assert.Equal(["RL9002", "RL9002"], Analyze(Parent + "C [P] :: operation default.", "0.2.0").Diagnostics.Select(d => d.Code));

    [Fact]
    public void Many_orders_are_checked_quickly()
    {
        const int count = 2000;
        var source = string.Concat(Enumerable.Range(0, count).Select(i => $"Step{i} :: a Score : operation <s>{(i == 0 ? "" : $" after Step{i - 1}")}.\n"));

        Assert.Empty(Analyze(source).Diagnostics);
        AssertReports(source + $"Last :: a Score : operation <s> after Step{count - 1}, before Step0.\n", "RL2031");
    }
}
