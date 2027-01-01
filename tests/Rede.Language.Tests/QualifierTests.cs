using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Syntax;
using Rede.Language.Text;

namespace Rede.Language.Tests;

/// <summary>Qualifiers on contexts and records, and asking them of values (L024).</summary>
public class QualifierTests
{
    private const string Declarations = """
        Score :: a Num : context;
            this is even : => this % 2 = 0;
            this is one, two, and three : => this = 1;
            this has won : => this > 9.
        Player :: a String : record name;
            this is known : => not (this(name) = "").
        Team :: a Player and a Num : context itself, size;
            this is full : => this(size) = 5;
            this has won : => True.
        Flag :: a Bool : context.
        Mark :: a Bool : context set.

        """;

    private static AnalysisResult Analyze(string source, string version = "0.3.0", params CapabilityPackage[] capabilities) =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From(source, "main.rede")],
            Capabilities = [.. capabilities],
            Options = new AnalysisOptions { LanguageVersion = version },
        });

    private static string[] Codes(AnalysisResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    private static AnalysisResult AnalyzeCondition(string condition) => Analyze($"{Declarations}Try :: Score, Team, Flag : operation <score, team, flag> when {condition}? evaluate flag.");

    private static AnalysisResult AnalyzeLogic(string logic) => Analyze($"{Declarations}Try :: Score, Team, Flag : operation <score, team, flag>? {logic}.");

    /// <summary>A value on one line, with parentheses around what a qualifier is asked about.</summary>
    private static string Written(IrExpression value) => value switch
    {
        IrQualifierUse use => $"({Written(use.Value)}) {use.Phrase} [{use.DataType.Name}]{string.Concat(use.Arguments.Select(a => $" ({Written(a)})"))}",
        IrLogic logic => $"{Written(logic.Left)} {(logic.IsOr ? "or" : "and")} {Written(logic.Right)}",
        IrNot not => $"not {Written(not.Value)}",
        IrComparison comparison => $"{Written(comparison.Left)} {comparison.Comparison} {Written(comparison.Right)}",
        IrLiteral literal => literal.Value.ToString()!,
        IrRead read => $"{Written(read.Value)}.{read.Name}",
        IrInput input => input.Name,
        IrNamed named => named.Name,
        IrThis => "this",
        IrNegative negative => $"-{Written(negative.Value)}",
        IrOperator operation => $"{Written(operation.Left)} {operation.Operator} {Written(operation.Right)}",
        IrAs @as => $"{Written(@as.Value)} as {@as.Context.Name}",
        _ => value.ToString(),
    };

    [Theory]
    [InlineData("score is even", "(score) is even [Score]")]
    [InlineData("score + 1 is even", "(score Add 1) is even [Score]")]
    [InlineData("3 as Score is even", "(3 as Score) is even [Score]")]
    [InlineData("(3 as Score) is even", "(3 as Score) is even [Score]")]
    [InlineData("not score is even && team is full", "not (score) is even [Score] and (team) is full [Team]")]
    [InlineData("(score is even) = flag", "(score) is even [Score] Equal flag.itself")]
    [InlineData("team is known", "(team.itself) is known [Player]")]
    [InlineData("team has won || score has won", "(team) has won [Team] or (score) has won [Score]")]
    [InlineData("score is one, two, and three", "(score) is one, two, and three [Score]")]
    [InlineData("score is one, two, and three, when team is full", "(score) is one, two, and three [Score]")]
    public void Finds_the_qualifier_of_a_value(string condition, string expected)
    {
        var result = AnalyzeCondition(condition);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(expected, Written(Assert.IsType<IrHolds>(Assert.Single(result.Program.Operations).Qualifications[0]).Value));
    }

    [Theory]
    [InlineData("score is evn", "RL2045", "The context 'Score' has no qualifier 'is evn'; did you mean 'is even'?")]
    [InlineData("score is full", "RL2045", "The context 'Score' has no qualifier 'is full'; it has 'is even', 'is one, two, and three', 'has won'.")]
    [InlineData("score has wn", "RL2045", "The context 'Score' has no qualifier 'has wn'; did you mean 'has won'?")]
    [InlineData("team is knwn", "RL2045", "The context 'Team' has no qualifier 'is knwn'; did you mean 'is known'?")]
    [InlineData("flag is even", "RL2045", "The context 'Flag' has no qualifier 'is even'; use '=' to compare values.")]
    [InlineData("1 is even", "RL2045", "A Num has no qualifier 'is even'; use '=' to compare values.")]
    [InlineData("score is even = True", "RL1020", "To compare this with '=', put it in parentheses.")]
    [InlineData("unknown is even", "RL2014", null)]
    [InlineData("unknown is unknown", "RL2014", null)]
    [InlineData("this is even", "RL2047", null)]
    [InlineData("score", "RL1014", null)]
    public void Reports_questions_that_cannot_be_asked(string condition, string code, string? message)
    {
        var diagnostic = Assert.Single(AnalyzeCondition(condition).Diagnostics);

        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(message ?? diagnostic.Message, diagnostic.Message);
    }

    [Theory]
    [InlineData("flag is score is even")]
    [InlineData("even is score is even, flag is even")]
    [InlineData("evaluate (score is even) as Flag")]
    [InlineData("evaluate Mark [set[score is even]], evaluate score")]
    [InlineData("even is score is one, two, and three, flag is even")]
    [InlineData("evaluate <Mark [set[(score is one, two, and three)]], score>")]
    [InlineData("evaluate <Mark [set[score is one, two, and three]], score>", "RL1021")]
    public void Can_be_used_where_a_value_belongs(string logic, params string[] codes)
    {
        Assert.Equal(codes, Codes(AnalyzeLogic(logic)));
    }

    [Fact]
    public void A_name_can_have_the_words_of_a_phrase()
    {
        // 'other' isn't asked about here, so the words are only a name.
        var result = Analyze($"{Declarations}Try :: Score, Flag : operation <other, box has won> when box has won? evaluate other.");

        Assert.Empty(result.Diagnostics);
        Assert.Equal("box has won.itself", Written(Assert.IsType<IrHolds>(Assert.Single(result.Program.Operations).Qualifications[0]).Value));
    }

    [Fact]
    public void Several_valid_readings_are_an_error()
    {
        const string Operation = "Try :: Score, Flag : operation <box, box has won> when {0}? evaluate box.";
        var ambiguous = Analyze(Declarations + Operation.Replace("{0}", "box has won", StringComparison.Ordinal));
        var clear = Analyze(Declarations + Operation.Replace("{0}", "(box) has won", StringComparison.Ordinal));

        Assert.Equal("This can be read in 2 ways. Put parentheses around the value that is asked about, as in '(box) has won'.", Assert.Single(ambiguous.Diagnostics).Message);
        Assert.Empty(clear.Diagnostics);
    }

    [Theory]
    [InlineData("this is a : => this is b; this is b : => True")]
    [InlineData("this is a : => this is b; this is b : => this is a", "RL2044")]
    [InlineData("this is a : => this is a", "RL2044")]
    [InlineData("this is a : => this is b || this is b; this is b : => this is c; this is c : => this is b", "RL2044")]
    [InlineData("this is a : => this", "RL2042")]
    [InlineData("this is a : => True; this is a : => False", "RL2043")]
    [InlineData("this is\n a : => True; this  is a : => False", "RL2043")]
    [InlineData("this when after is : => True; this to as : => this when after is")]
    [InlineData("this is a : () => True", "RL1019")]
    [InlineData("this is a : b, c => True", "RL1019")]
    [InlineData("this is a => True", "RL1001")]
    [InlineData("this is a :", "RL1001")]
    [InlineData("this : => True", "RL1018")]
    [InlineData("this , is a : => True", "RL1018")]
    [InlineData("this is, , a : => True", "RL1018")]
    [InlineData("this is a b = 1 => True; this is c : => True", "RL1018")]
    [InlineData("this is a : => 1 = 1 2; this is b : => this is b", "RL1001", "RL2044")]
    [InlineData("this is a : => y = 1", "RL2014")]
    [InlineData("this is a : => itself", "RL2024")]
    public void Checks_declarations(string qualifiers, params string[] codes)
    {
        Assert.Equal(codes, Codes(Analyze($"X :: a Num : context; {qualifiers}.")).Take(Math.Max(1, codes.Length)));
    }

    private const string Shapes = """
        Salt and Pepper :: a Num : context.
        Place :: Num, Num : context x, y;
            this matches Num and Num : a, b => this(x) = a && this(y) = b;
            this matches Num, Num, and Num : a, b, c => True;
            this matches Num : a => this matches a and a;
            this is near Place : other => this matches other(x) and other(y);
            this is within Num of Place : distance, other => True;
            this tastes of Salt and Pepper : spice => spice > 0;
            this has String written on it : text => text = "a".

        """;

    private static AnalysisResult AnalyzeUse(string condition) =>
        Analyze($"{Shapes}Try :: Place, Place, Salt and Pepper : operation <place, other, salt> when {condition}? evaluate <place, other>.");

    [Theory]
    [InlineData("place matches 1 and 2", "(place) matches Num and Num [Place] (1) (2)")]
    [InlineData("place matches 1 + 2 * 3 and -other(y)", "(place) matches Num and Num [Place] (1 Add 2 Multiply 3) (-other.y)")]
    [InlineData("place matches 3", "(place) matches Num [Place] (3)")]
    [InlineData("place matches salt", "(place) matches Num [Place] (salt.itself)")]
    [InlineData("place matches 1, 2, and 3, without Other", "(place) matches Num, Num, and Num [Place] (1) (2) (3)")]
    [InlineData("place matches 1, when place matches 2", "(place) matches Num [Place] (1)")]
    [InlineData("place is near other", "(place) is near Place [Place] (other)")]
    [InlineData("place is within (1 + 1) of other", "(place) is within Num of Place [Place] (1 Add 1) (other)")]
    [InlineData("place tastes of salt", "(place) tastes of Salt and Pepper [Place] (salt)")]
    [InlineData("place has \"of \\(1 to String) and\" written on it", null)]
    [InlineData("place has other(x) to String written on it", null)]
    public void Values_stand_where_the_types_are(string condition, string? expected)
    {
        var result = AnalyzeUse(condition.Replace(", without Other", "", StringComparison.Ordinal));

        Assert.Empty(result.Diagnostics);
        var value = Written(Assert.IsType<IrHolds>(Assert.Single(result.Program.Operations).Qualifications[0]).Value);
        Assert.Equal(expected ?? value, value);
    }

    [Theory]
    [InlineData("place matches 1 and", "RL2045", "The context 'Place' has no qualifier 'matches 1 and'; it has 'matches Num and Num', 'matches Num, Num, and Num', 'matches Num' and others.")]
    [InlineData("place is within 3 off other", "RL2045", null)]
    [InlineData("place matches \"a\" and 2", "RL2011", "A String can't be used as 'a' of 'this matches Num and Num', which is a Num.")]
    [InlineData("place is near 1", "RL2011", "A Num can't be used as 'other' of 'this is near Place', which is the context 'Place'.")]
    [InlineData("place tastes of 1", "RL2011", "A Num can't be used as 'spice' of 'this tastes of Salt and Pepper', which is the context 'Salt and Pepper'; use 'as Salt and Pepper'.")]
    [InlineData("place matches unknown", "RL2014", null)]
    [InlineData("place matches 1 = True", "RL1020", null)]
    [InlineData("1 matches 1", "RL2045", "A Num has no qualifier 'matches 1'; use '=' to compare values.")]
    public void Reports_values_that_do_not_fit(string condition, string code, string? message)
    {
        var diagnostic = Assert.Single(AnalyzeUse(condition).Diagnostics);

        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(message ?? diagnostic.Message, diagnostic.Message);
    }

    [Theory]
    [InlineData("this a Num : n => True")]
    [InlineData("this a Num, Num : n, m => True")]
    [InlineData("this a Num, or Num : n, m => m = n")]
    [InlineData("this a X : x => x a x; this b : => True", "RL2044")]
    [InlineData("this a Num : n => True; this a String : n => True", "RL2043")]
    [InlineData("this a Num Num : n, m => True", "RL1018")]
    [InlineData("this Num a : n => True", "RL1018")]
    [InlineData("this a Int : n => True", "RL2016")]
    [InlineData("this a Num : => True", "RL2002")]
    [InlineData("this a Num : n, m => True", "RL2002")]
    [InlineData("this a Num or Num : n, n => True", "RL2005")]
    [InlineData("this a Num : n, => True", "RL1010")]
    [InlineData("this a Num : n => m = 1", "RL2014")]
    public void Checks_the_values_that_are_declared(string qualifiers, params string[] codes) =>
        Assert.Equal(codes, Codes(Analyze($"X :: a Num : context; {qualifiers}.")));

    [Fact]
    public void Names_with_the_words_of_a_phrase_can_be_told_apart()
    {
        // 'a and b and c' has three readings, and only the names decide which one is meant.
        static AnalysisResult Read(string names) =>
            Analyze($"{Shapes}Try :: Place, Salt and Pepper, Salt and Pepper, Salt and Pepper : operation <place, {names}> when place matches a and b and c? evaluate place.");

        Assert.Empty(Read("a, b and c, d").Diagnostics);
        Assert.Empty(Read("a and b, c, d").Diagnostics);
        Assert.Empty(Read("a and b and c, d, e").Diagnostics);
        Assert.Equal(["RL2046"], Codes(Read("a, a and b and c, b and c")));
    }

    [Fact]
    public void Long_ambiguous_phrases_are_read_quickly()
    {
        var words = string.Join(" and ", Enumerable.Repeat("a", 200));
        var result = Analyze($"X :: a Num : context; this a {string.Join(" and ", Enumerable.Repeat("Num", 20))} : {string.Join(", ", Enumerable.Range(0, 20).Select(i => "n" + (char)('a' + i)))} => True. "
            + $"Try :: X : operation <x> when x a {words}? evaluate x.");

        Assert.NotEmpty(result.Diagnostics);
    }

    [Fact]
    public void Need_language_version_0_3_0() =>
        Assert.Contains("RL9002", Codes(Analyze("X :: a Num : context; this is a : => 1.", "0.2.0")));

    [Fact]
    public void A_capability_can_declare_them_for_programs()
    {
        var capability = new CapabilityPackage("desk", "1.0.0", [SourceText.From("Paper :: a Num : context; this is blank : => this = 0.", "desk.rede")]) { LanguageVersion = "0.3.0" };
        var result = Analyze("Draw :: on Paper : operation <paper> when paper is blank? evaluate paper.", "0.3.0", capability);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("desk:Paper", Assert.Single(result.Program.Operations).DependsOn.Select(d => d.ToString()));
    }

    [Fact]
    public void Are_in_the_exported_program()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(AnalyzeCondition("score is even").Program), RedeJson.Compact.IrProgramDto);

        Assert.Contains("\"qualifiers\":[{\"phrase\":\"is even\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"this\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"qualifier\",\"dataType\":\"$app:Score\",\"phrase\":\"is even\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"qualifiers\":[]", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Deeply_nested_questions_are_read_quickly()
    {
        var value = string.Concat(Enumerable.Repeat("(", 30)) + "flag is so" + string.Concat(Enumerable.Repeat(") as Flag is so", 30));
        var result = Analyze($"Flag :: a Bool : context; this is so : => this; this has it : => this. Try :: Flag : operation <flag> when {value}? evaluate flag.");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Keep_every_character()
    {
        const string Source = "X :: a Num : context; `a` this  is a, b :=> this =1 ;this x:=>this is  a , b.";

        Assert.Equal(Source, SyntaxTree.Parse(Source).Root.ToFullString());
    }
}
