using System.Collections.Immutable;
using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts;
using Rede.Language.Contracts.Ir;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Semantics;
using Rede.Language.Text;
using static Rede.Language.Tests.Numbers;

namespace Rede.Language.Tests;

public class AnalyzerTests
{
    private static string[] Codes(AnalysisResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    private static CapabilityPackage Package(string id, params (string Path, string Text)[] documents) =>
        new(id, "1.0.0", [.. documents.Select(d => SourceText.From(d.Text, d.Path))]);

    [Fact]
    public void Includes_capability_packages_and_their_documents_with_origins()
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From("`app`", "main.rede")],
            Capabilities = [Package("rede.console", ("console/console.rede", "`declarations`"))],
        });

        Assert.Empty(result.Diagnostics);
        Assert.True(result.Program.IsComplete);
        var capability = Assert.Single(result.Program.Capabilities);
        Assert.Equal(("rede.console", "1.0.0"), (capability.Id, capability.Version));
        Assert.Equal(
            [("console/console.rede", "rede.console"), ("main.rede", "$app")],
            result.Program.Documents.Select(d => (d.Path, d.Origin.ToString())));
    }

    [Fact]
    public void Reports_syntax_errors_in_capability_documents()
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Capabilities = [Package("rede.console", ("console.rede", "."))],
        });

        var diagnostic = Assert.Single(result.Diagnostics, d => d.IsError);
        Assert.Equal("RL1002", diagnostic.Code);
        Assert.Equal("console.rede", diagnostic.Location!.Path);
        Assert.False(result.Program.IsComplete);
    }

    [Fact]
    public void Rejects_duplicate_and_invalid_capabilities()
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Capabilities = [Package("rede.console"), Package("rede.console"), Package(" ")],
        });

        Assert.Equal(["RL3001", "RL3002"], Codes(result));
        Assert.Single(result.Program.Capabilities);
    }

    [Theory]
    [InlineData("@acme/Console", "2026.12-beta")]
    [InlineData("pkg:nuget/Acme.Console", "sha256:abc123")]
    public void Treats_capability_identity_as_opaque(string id, string version)
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Capabilities = [new CapabilityPackage(id, version, [])],
        });

        Assert.Empty(result.Diagnostics);
        Assert.Equal((id, version), (result.Program.Capabilities[0].Id, result.Program.Capabilities[0].Version));
    }

    [Fact]
    public void A_capability_called_app_is_distinct_from_the_application()
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From("Ours :: context.", "main.rede")],
            Capabilities = [Package("app", ("app.rede", "Theirs :: context."))],
        });

        Assert.Empty(result.Diagnostics);
        Assert.Equal(["app:Theirs", "$app:Ours"], result.Program.Contexts.Select(c => c.Id.ToString()));
    }

    [Fact]
    public void Rejects_a_capability_id_that_begins_with_the_reserved_prefix()
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput { Capabilities = [Package("$app"), Package("a$pp")] });

        Assert.Equal(["RL3003"], Codes(result));
        Assert.Equal("a$pp", Assert.Single(result.Program.Capabilities).Id);
    }

    [Theory]
    [InlineData("1.0", "1")]
    [InlineData("-3.0", "-3")]
    [InlineData("1.50", "1.5")]
    public void A_default_may_have_a_decimal_point_since_0_2(string standIn, string value)
    {
        AnalysisResult Analyze(string version) => RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From($"Some Num :: Num : context itself[{standIn}].")],
            Options = new AnalysisOptions { LanguageVersion = version },
        });

        var result = Analyze("0.2.0");
        Assert.Empty(result.Diagnostics);
        Assert.Equal(Num(value), Assert.Single(result.Program.Contexts[0].Fields).Default!.Value);

        var diagnostic = Assert.Single(Analyze("0.1.0").Diagnostics);
        Assert.Equal("RL9002", diagnostic.Code);
        Assert.Contains("0.2.0", diagnostic.Message);
    }

    [Theory]
    [InlineData("Start :: operation when initialized? evaluate 7 as Score.")]
    [InlineData("Start :: operation when initialized? evaluate -2.5 as Score.")]
    [InlineData("Start :: operation when initialized? evaluate \"x\" as P.\nP :: String : record.")]
    public void A_0_1_program_is_told_which_version_a_newer_feature_needs(string source)
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From(source), SourceText.From("Score :: Num : context.")],
            Options = new AnalysisOptions { LanguageVersion = "0.1.0" },
        });

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("RL9002", diagnostic.Code);
        Assert.EndsWith("requires language version 0.2.0 or later.", diagnostic.Message);
    }

    [Theory]
    [InlineData("0.1", "0.1.0")]
    [InlineData("0.2", "0.2.0")]
    [InlineData("0.2.0", "0.2.0")]
    public void A_version_without_a_patch_is_the_same_as_patch_0(string written, string version)
    {
        Assert.True(LanguageVersion.TryParse(written, out var parsed));
        Assert.True(parsed.IsSupported);

        var result = AnalyzeWithCapability(written, written);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is "RL3004" or "RL9001");
        Assert.Equal(version, ContractMapper.ToDto(result.Program).LanguageVersion);
    }

    [Theory]
    [InlineData("9.9")]
    [InlineData("0.2.1")]
    [InlineData("0")]
    [InlineData("0.2.")]
    [InlineData("0.2.0.0")]
    public void Rejects_unsupported_language_versions(string version)
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Options = new AnalysisOptions { LanguageVersion = version },
        });

        Assert.Equal(["RL9001"], Codes(result));
    }

    private const string OldNames = """
        Reply to Visitor :: a String : context.
        Say Reply :: says a Reply to Visitor : operation <is it>? evaluate is it.
        Welcome :: operation when initialized? evaluate "Welcome!" as Reply to Visitor.
        """;

    private static AnalysisResult AnalyzeWithCapability(string? programVersion, string? capabilityVersion, string capability = OldNames) =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From("Log Reply :: logs a Reply to Visitor : operation <reply>.", "main.rede")],
            Capabilities = [Package("acme.desk", ("desk.rede", capability)) with { LanguageVersion = capabilityVersion }],
            Options = new AnalysisOptions { LanguageVersion = programVersion },
        });

    [Theory]
    [InlineData("0.2.0", "0.1.0", true)]
    [InlineData("0.1.0", null, true)]
    [InlineData("0.1.0", "0.2.0", false)]
    [InlineData("0.2.0", null, false)]
    [InlineData(null, null, false)]
    public void A_capability_is_read_as_the_version_it_was_written_for(string? program, string? capability, bool valid)
    {
        var result = AnalyzeWithCapability(program, capability);

        Assert.Equal(valid, result.Program.IsComplete);
        Assert.Equal(program ?? LanguageVersion.Latest.ToString(), result.Program.LanguageVersion.ToString());
    }

    [Theory]
    [InlineData("9.9")]
    [InlineData("soon")]
    public void A_capability_that_needs_a_version_the_tool_lacks_is_named(string version)
    {
        var diagnostic = Assert.Single(AnalyzeWithCapability("0.1.0", version, "Reply :: a String : context.").Diagnostics, d => d.Code == "RL3004");

        Assert.Contains("'acme.desk'", diagnostic.Message);
        Assert.Contains($"'{version}'", diagnostic.Message);
        Assert.Contains("0.1.0, 0.2.0", diagnostic.Message);
    }

    [Fact]
    public void A_new_keyword_in_a_name_is_called_a_keyword()
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput { Documents = [SourceText.From("Reply to Visitor :: a String : context.")] });

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("RL1001", diagnostic.Code);
        Assert.EndsWith("found the keyword 'to'.", diagnostic.Message);
    }
}

/// <summary>G-NAME-1 and G-DATA-1 through G-DATA-4: binding context and record declarations.</summary>
public class DeclarationBindingTests
{
    private static AnalysisResult Analyze(string text) =>
        RedeAnalyzer.Analyze(new AnalysisInput { Documents = [SourceText.From(text, "main.rede")] });

    private static string[] Codes(AnalysisResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    private static IrDataType Type(AnalysisResult result, string name) =>
        result.Program.Contexts.Concat(result.Program.Records).Single(t => t.Id.Name == name);

    private static List<(string Name, string Type, bool Primary, object? Default, bool Explicit)> Fields(IrDataType type) =>
        [.. type.Fields.Select(f => (f.Name, f.Type.Name, f.IsPrimary, f.Default?.Value, f.IsDefaultExplicit))];

    [Fact]
    public void Binds_the_books_examples()
    {
        var result = Analyze("""
            `An adaptation of the built-in Num type.`
            Some Num :: Num : context itself[-1].
            Position :: a 2D location represented by Num and Num : context x[-1], y[-1].
            Plain Position :: Num, Num : context x, y.
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal([("itself", "Num", true, Num("-1"), true)], Fields(Type(result, "Some Num")));
        Assert.Equal([("x", "Num", false, Num("-1"), true), ("y", "Num", false, Num("-1"), true)], Fields(Type(result, "Position")));
        Assert.Equal([("x", "Num", false, Num("0"), false), ("y", "Num", false, Num("0"), false)], Fields(Type(result, "Plain Position")));
        Assert.Equal("a 2D location represented by Num and Num", Type(result, "Position").Description);
        Assert.All(result.Program.Contexts, c => Assert.Equal(IrDataTypeKind.Context, c.Kind));
    }

    [Fact]
    public void An_unnamed_single_type_is_the_primary_value()
    {
        var result = Analyze("Some Num :: Num : context.");

        Assert.Equal([("itself", "Num", true, Num("0"), false)], Fields(Type(result, "Some Num")));
    }

    [Fact]
    public void A_declaration_may_have_no_data()
    {
        var result = Analyze("Started :: a signal, with no data : context.");

        Assert.Empty(result.Diagnostics);
        Assert.Empty(Type(result, "Started").Fields);
    }

    [Fact]
    public void Records_are_separate_from_contexts_and_can_be_used_inside_them()
    {
        var result = Analyze("""
            Line :: from one Point to another Point : context start, finish.
            Point :: Num, Num : record x, y.
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(["Line"], result.Program.Contexts.Select(c => c.Id.Name));
        Assert.Equal(["Point"], result.Program.Records.Select(r => r.Id.Name));
        Assert.Equal([("start", "$app:Point", false, null, false), ("finish", "$app:Point", false, null, false)], Fields(Type(result, "Line")));
    }

    [Fact]
    public void The_longest_matching_name_wins()
    {
        var result = Analyze("""
            Count :: holds Some Num, then a Num : record a, b.
            Some Num :: Num : record.
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(["$app:Some Num", "Num"], Type(result, "Count").Fields.Select(f => f.Type.Name));
    }

    [Theory]
    [InlineData("holds some num and a Num", "Num")]      // case-sensitive: "some num" isn't "Some Num"
    [InlineData("holds Some, Num and Num", "Num, Num")]   // punctuation breaks a multi-word name
    [InlineData("a Number, Num.", "Num")]                // whole words only
    public void Names_match_whole_words_exactly(string description, string expectedTypes)
    {
        var result = Analyze($"""
            Count :: {description} : record value{(expectedTypes.Contains(',') ? ", other" : "")}.
            Some Num :: Num : record.
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(expectedTypes, string.Join(", ", Type(result, "Count").Fields.Select(f => f.Type.Name)));
    }

    [Fact]
    public void Everything_in_a_description_except_type_names_is_ignored()
    {
        var result = Analyze("Reading :: one Num; units: none — e.g. \"3.5\" (approx.), see notes! : context value.");

        // The ':' in "units:" ends the description, so "none — e.g. ..." is after it: an error. Keep descriptions colon-free.
        Assert.Contains("RL1003", Codes(result));

        result = Analyze("Reading :: one Num; units none — e.g. \"3.5\" (approx.), see notes! : context value.");
        Assert.Empty(result.Diagnostics);
        Assert.Equal([("value", "Num", false, Num("0"), false)], Fields(Type(result, "Reading")));
    }

    [Fact]
    public void Types_from_capabilities_and_other_documents_are_found()
    {
        var result = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From("Shape :: has an Anchor : context anchor.", "a.rede")],
            Capabilities = [new CapabilityPackage("geo", "1", [SourceText.From("Anchor :: Num, Num : record x, y.", "geo.rede")])],
        });

        Assert.Empty(result.Diagnostics);
        Assert.Equal("geo:Anchor", Assert.Single(Type(result, "Shape").Fields).Type.Name);
    }

    [Theory]
    [InlineData("A :: Num : context.\nA :: Num : record.", "RL2001")]                          // duplicate name
    [InlineData("Num :: Num : record.", "RL2001")]                                              // built-in name
    [InlineData("A :: Num and Num : context x.", "RL2002")]                                     // fewer names than types
    [InlineData("A :: Num and Num : context.", "RL2002")]                                       // several types need names
    [InlineData("A :: no types here : context x.", "RL2002")]                                   // names without types
    [InlineData("A :: Num : context.\nB :: holds an A : context a.", "RL2003")]                 // context inside a context
    [InlineData("A :: Num : context.\nB :: holds an A : record a.", "RL2003")]                  // context inside a record
    [InlineData("A :: Num and Num : context itself, itself.", "RL2004")]                        // itself twice
    [InlineData("A :: Num and Num : context x, x.", "RL2005")]                                  // duplicate data name
    [InlineData("A :: String : context x[1.5].", "RL2006")]                                     // not a String
    [InlineData("P :: Num : record.\nA :: a P : context p[1].", "RL2006")]                       // a number can't stand in for a record
    [InlineData("A :: a B : record b.\nB :: an A : record a.", "RL2007")]                       // records containing each other
    [InlineData("A :: an A : record a.", "RL2007")]                                             // record containing itself
    public void Reports_semantic_errors(string source, string code)
    {
        var result = Analyze(source);

        Assert.Equal([code], Codes(result));
        Assert.False(result.Program.IsComplete);
    }

    [Fact]
    public void Records_what_each_declaration_depends_on()
    {
        var result = Analyze("""
            Segment :: from one Point to another Point, near a Marker : context start, finish, near.
            Point :: Num, Num : record x, y.
            Marker :: a Point and a Num : record at, size.
            Lone :: just a Num : record value.
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(["$app:Point", "$app:Marker"], Type(result, "Segment").DependsOn.Select(id => id.ToString()));
        Assert.Equal(["$app:Point"], Type(result, "Marker").DependsOn.Select(id => id.ToString()));
        Assert.Empty(Type(result, "Point").DependsOn);
        Assert.Empty(Type(result, "Lone").DependsOn);
    }

    [Fact]
    public void A_context_named_in_error_is_still_a_dependency()
    {
        var result = Analyze("A :: Num : context.\nB :: holds an A : record a.");

        Assert.Equal(["$app:A"], Type(result, "B").DependsOn.Select(id => id.ToString()));
    }

    [Theory]
    [InlineData("Long :: a String : context.", "RL2015")]
    [InlineData("Count :: an Int : context.", "RL2016")]
    [InlineData("Count :: an Int and a Num : context a, b.", "RL2016")]
    [InlineData("Long Message :: a String : context.")]
    [InlineData("Note :: a Long Message : context.\nLong Message :: a String : record.")]
    public void Names_of_later_number_types_are_reserved(string source, params string[] codes)
    {
        Assert.Equal(codes, Codes(Analyze(source)));

        var old = RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From(source)],
            Options = new AnalysisOptions { LanguageVersion = "0.1.0" },
        });
        Assert.DoesNotContain(old.Diagnostics, d => d.Code is "RL2015" or "RL2016");
    }

    [Fact]
    public void Errors_point_at_the_offending_text()
    {
        var result = Analyze("A :: Num : context.\nB :: holds an A : context a.");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((2, 15), (diagnostic.Location!.Start.Line + 1, diagnostic.Location.Start.Column + 1));
    }

    [Fact]
    public void Records_type_locations_for_tools()
    {
        var result = Analyze("Position :: two Num values : context x, y.");

        var x = Type(result, "Position").Fields[0];
        Assert.Equal(new TextSpan(16, 3), x.TypeLocation!.Span);
        Assert.Equal(new TextSpan(37, 1), x.Location!.Span);
    }
}

/// <summary>
/// These tests build IR by hand, including the ordering no source can state yet, to pin down the
/// IR's printed and serialized forms (the contract that other tools consume).
/// </summary>
public class IrContractTests
{
    private static readonly IrOrigin Console = IrOrigin.Capability("rede.console");

    private static IrProgram SampleProgram()
    {
        var output = new IrSymbolId(Console, "Text Output");
        var greeting = new IrSymbolId(IrOrigin.Application, "Greeting");
        var point = new IrSymbolId(IrOrigin.Application, "Point");
        var write = new IrSymbolId(Console, "Write");
        var greet = new IrSymbolId(IrOrigin.Application, "Greet");

        return new IrProgram(
            LanguageVersion.Latest,
            [new IrCapability("rede.console", "1.0.0")],
            [new IrDocument("console/console.rede", Console), new IrDocument("main.rede", IrOrigin.Application)],
            [
                new IrDataType(output, IrDataTypeKind.Context, "a Num", [new IrField("itself", RedeType.Num, true, new IrLiteral(RedeType.Num, Num("0"), null), false, null, null)], [], null),
                new IrDataType(greeting, IrDataTypeKind.Context, "a Point", [new IrField("at", RedeType.Named("$app:Point"), false, null, false, null, null)], [point], null),
            ],
            [
                new IrDataType(point, IrDataTypeKind.Record, "Num, Num", [new IrField("x", RedeType.Num, false, new IrLiteral(RedeType.Num, Num("-1"), null), true, null, null)], [], null),
            ],
            [
                new IrOperation(
                    write, "writes Text Output", [new IrParameter("output", RedeType.Named(output.ToString()), null, null)],
                    [], [], [], IsExternal: true, [output], null),
                new IrOperation(
                    greet, "", [],
                    [new IrWhenInitialized(null)],
                    [new IrOrdering(IrOrderingRelation.Before, write)],
                    ImmutableArray.Create<IrStatement>(
                        new IrEvaluate(new IrAs(new IrLiteral(RedeType.Num, Num("42"), null), output, null), null)),
                    IsExternal: false, [output], null),
            ],
            isComplete: true);
    }

    [Fact]
    public void Prints_declarations()
    {
        var printed = IrPrinter.Print(SampleProgram()).ReplaceLineEndings("\n");

        Assert.Equal(
            """
            program (language 0.2.0, complete)
              capability rede.console@1.0.0
              document console/console.rede (rede.console)
              document main.rede ($app)
              context rede.console:Text Output "a Num"
                field itself : Num (primary), default 0
              context $app:Greeting "a Point"
                depends on $app:Point
                field at : $app:Point, default from $app:Point
              record $app:Point "Num, Num"
                field x : Num, default -1 (stand-in)
              operation rede.console:Write "writes Text Output" (external)
                depends on rede.console:Text Output
                parameter output : rede.console:Text Output
              operation $app:Greet
                depends on rede.console:Text Output
                when initialized
                before rede.console:Write
                body
                  evaluate
                    as rede.console:Text Output
                      literal Num 42

            """.ReplaceLineEndings("\n"),
            printed);
    }

    [Fact]
    public void Serializes_with_symbol_ids_and_kind_discriminators()
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(SampleProgram()), RedeJson.Compact.IrProgramDto);
        var dto = JsonSerializer.Deserialize(json, RedeJson.Compact.IrProgramDto)!;

        Assert.Contains("\"kind\":\"evaluate\"", json);
        Assert.Contains("\"kind\":\"as\"", json);
        Assert.Contains("\"kind\":\"whenInitialized\"", json);

        var output = dto.Contexts[0];
        Assert.Equal(("rede.console:Text Output", "Text Output", "rede.console", "a Num"), (output.Id, output.Name, output.Origin, output.Description));
        var itself = Assert.Single(output.Fields);
        Assert.Equal(("itself", "Num", true, "0", false), (itself.Name, itself.Type, itself.IsPrimary, itself.Default!.Value, itself.IsDefaultExplicit));

        var point = Assert.Single(dto.Records);
        Assert.Equal(("-1", true), (point.Fields[0].Default!.Value, point.Fields[0].IsDefaultExplicit));
        Assert.Null(dto.Contexts[1].Fields[0].Default);
        Assert.Equal(["$app:Point"], dto.Contexts[1].DependsOn);
        Assert.Empty(output.DependsOn);

        var write = dto.Operations[0];
        Assert.Equal(("rede.console:Write", true, "writes Text Output"), (write.Id, write.IsExternal, write.Description));
        Assert.Equal(("output", "rede.console:Text Output"), (Assert.Single(write.Parameters).Name, write.Parameters[0].Type));
        Assert.Empty(write.Body);

        var greet = dto.Operations[1];
        Assert.IsType<IrWhenInitializedDto>(Assert.Single(greet.Qualifications));
        Assert.Equal("before", Assert.Single(greet.Ordering).Relation);
        Assert.Equal(["rede.console:Text Output"], greet.DependsOn);
        var evaluate = Assert.IsType<IrEvaluateStatementDto>(Assert.Single(greet.Body));
        var asValue = Assert.IsType<IrAsDto>(evaluate.Target);
        Assert.Equal(("rede.console:Text Output", "42"), (asValue.Context, Assert.IsType<IrLiteralDto>(asValue.Value).Value));
    }
}

public class ContractSerializationTests
{
    [Fact]
    public void Omitted_optional_properties_keep_their_defaults()
    {
        var dto = JsonSerializer.Deserialize("""{"id":"x","version":"1"}""", RedeJson.Compact.CapabilityPackageManifestDto)!;

        Assert.Empty(dto.Sources);
        Assert.Equal(ContractVersions.CapabilityPackage, dto.SchemaVersion);
    }
}

/// <summary>G-OP-1 to G-OP-3, G-EVAL-1, G-VAL-1, G-VAL-2: binding operations.</summary>
public class OperationBindingTests
{
    private const string Console = """
        Console Message :: a String of text to show in the console : context.
        Write Console Message :: writes a Console Message to the console : operation <message>.
        """;

    private static AnalysisResult Analyze(string app, string? capability = Console) =>
        RedeAnalyzer.Analyze(new AnalysisInput
        {
            Documents = [SourceText.From(app, "main.rede")],
            Capabilities = capability is null ? [] : [new CapabilityPackage("console", "1", [SourceText.From(capability, "console.rede")])],
        });

    private static string[] Codes(AnalysisResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    private static IrOperation Operation(AnalysisResult result, string name) =>
        result.Program.Operations.Single(o => o.Id.Name == name);

    [Fact]
    public void Binds_hello_world()
    {
        var result = Analyze("""
            Output Hello World ::
                operation when initialized?
                    evaluate "Hello World!" as Console Message.
            """);

        Assert.Empty(result.Diagnostics);
        Assert.True(result.Program.IsComplete);

        var operation = Operation(result, "Output Hello World");
        Assert.Equal("", operation.Description);
        Assert.Empty(operation.Parameters);
        Assert.IsType<IrWhenInitialized>(Assert.Single(operation.Qualifications));
        Assert.False(operation.IsExternal);
        Assert.Equal(["console:Console Message"], operation.DependsOn.Select(d => d.ToString()));

        var evaluate = Assert.IsType<IrEvaluate>(Assert.Single(operation.Body));
        var asValue = Assert.IsType<IrAs>(evaluate.Target);
        Assert.Equal("console:Console Message", asValue.Context.ToString());
        Assert.Equal("console:Console Message", asValue.Type.Name);
        Assert.Equal("Hello World!", Assert.IsType<IrLiteral>(asValue.Value).Value);
        Assert.Equal(RedeType.String, asValue.Value.Type);
    }

    [Theory]
    [InlineData("7", "7")]
    [InlineData("-1", "-1")]
    [InlineData("- 2.50", "-2.5")]
    [InlineData("99999999999999999999999999999999999999999", "99999999999999999999999999999999999999999")]
    public void A_number_becomes_a_context(string written, string value)
    {
        var result = Analyze($"Score :: a Num of points : context.\nStart :: operation when initialized? evaluate {written} as Score.");

        Assert.Empty(result.Diagnostics);
        var score = Assert.IsType<IrAs>(Assert.IsType<IrEvaluate>(Assert.Single(Operation(result, "Start").Body)).Target);
        Assert.Equal("$app:Score", score.Context.ToString());
        var literal = Assert.IsType<IrLiteral>(score.Value);
        Assert.Equal((RedeType.Num, Num(value)), (literal.Type, literal.Value));

        var json = JsonSerializer.Serialize(ContractMapper.ToDto(result.Program), RedeJson.Compact.IrProgramDto);
        Assert.Contains($"\"value\":\"{value}\"", json);
    }

    [Fact]
    public void A_capability_operation_without_logic_is_external()
    {
        var result = Analyze("");

        var write = Operation(result, "Write Console Message");
        Assert.True(write.IsExternal);
        Assert.Equal("writes a Console Message to the console", write.Description);
        var parameter = Assert.Single(write.Parameters);
        Assert.Equal(("message", "console:Console Message"), (parameter.Name, parameter.Type.Name));
        Assert.Empty(write.Qualifications);
        Assert.Empty(write.Body);
    }

    [Fact]
    public void An_application_operation_without_logic_is_not_external()
    {
        var result = Analyze("Started :: operation when initialized.");

        Assert.Empty(result.Diagnostics);
        Assert.False(Operation(result, "Started").IsExternal);
    }

    [Fact]
    public void Without_the_capability_the_context_is_unknown()
    {
        var result = Analyze("Hello :: operation when initialized? evaluate \"Hi\" as Console Message.", capability: null);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("RL2008", diagnostic.Code);
        Assert.Contains("'Console Message'", diagnostic.Message);
        Assert.False(result.Program.IsComplete);
    }

    [Theory]
    [InlineData("A :: operation when initialized? evaluate \"x\".", "RL2012")]                                   // a String isn't a context
    [InlineData("A :: operation when initialized? evaluate \"x\" as Consol Message.", "RL2008")]                  // unknown name
    [InlineData("P :: String : record.\nA :: operation when initialized? evaluate \"x\" as P.", "RL2012")]        // a record can't be evaluated
    [InlineData("A :: operation when initialized? evaluate 7.", "RL2012")]                                         // neither can a number
    [InlineData("A :: operation when initialized? evaluate 7 as Console Message.", "RL2011")]                      // a Num isn't a String
    [InlineData("A :: operation when initialized? evaluate \"x\" as Write Console Message.", "RL2009")]           // an operation isn't a context
    [InlineData("Flag :: context.\nA :: operation when initialized? evaluate \"x\" as Flag.", "RL2010")]          // no primary value
    [InlineData("Count :: Num : context.\nA :: operation when initialized? evaluate \"x\" as Count.", "RL2011")]  // String isn't a Num
    [InlineData("A :: a Console Message and a Console Message : operation <m>.", "RL2002")]                        // two types, one name
    [InlineData("A :: a Console Message : operation when initialized.", "RL2002")]                                 // a type, no names
    [InlineData("A :: a Console Message : operation.", "RL1011")]                                                  // no evaluation condition: said once
    [InlineData("A :: a Console Message with a Console Message : operation <a, b> when initialized.", "RL2013")]    // startup has one of each type
    [InlineData("A :: a Console Message with a Console Message : operation <a, b> when initialized, when initialized.", "RL2013")] // said once
    [InlineData("A :: a Console Message and a Console Message : operation <m, m>.", "RL2005")]                     // duplicate parameter
    [InlineData("A :: a Num : operation <n>.", "RL2009")]                                                         // parameters must be contexts
    [InlineData("Output Hello World :: operation when initialized.\nOutput Hello World :: context.", "RL2001")]                    // one set of names
    public void Reports_semantic_errors(string source, string code)
    {
        var result = Analyze(source);

        Assert.Equal([code], Codes(result));
        Assert.False(result.Program.IsComplete);
    }

    [Theory]
    [InlineData("A :: a Note : operation <n> when initialized.")]
    [InlineData("A :: a Note with a Console Message : operation <n, m> when initialized, when n = \"\"? evaluate m.")]
    public void An_operation_can_require_contexts_at_startup(string operation)
    {
        var result = Analyze("Note :: a String : context.\n" + operation);

        Assert.Empty(result.Diagnostics);
        Assert.Contains(Operation(result, "A").Qualifications, q => q is IrWhenInitialized);
    }

    [Fact]
    public void Binds_parameters_in_description_order()
    {
        var result = Analyze("""
            Visitor :: a String : context.
            Greet :: greets a Visitor with a Console Message : operation <guest, greeting>.
            """);

        Assert.Empty(result.Diagnostics);
        var greet = Operation(result, "Greet");
        Assert.Equal(
            [("guest", "$app:Visitor"), ("greeting", "console:Console Message")],
            greet.Parameters.Select(p => (p.Name, p.Type.Name)));
        Assert.Equal(["$app:Visitor", "console:Console Message"], greet.DependsOn.Select(d => d.ToString()));
    }

    [Fact]
    public void Evaluates_several_contexts_together()
    {
        var result = Analyze("""
            Visitor :: a String : context.
            Greet :: greets a Visitor with a Console Message : operation <guest, greeting>.
            Start :: operation when initialized? evaluate <"Hello" as Console Message, "Ada" as Visitor>.
            """);

        Assert.Empty(result.Diagnostics);
        var start = Operation(result, "Start");
        var operable = Assert.IsType<IrOperable>(Assert.IsType<IrEvaluate>(Assert.Single(start.Body)).Target);
        Assert.Equal(["console:Console Message", "$app:Visitor"], operable.Contexts.Select(c => c.Type.Name));
        Assert.Equal(["console:Console Message", "$app:Visitor"], start.DependsOn.Select(d => d.ToString()));

        var json = JsonSerializer.Serialize(ContractMapper.ToDto(result.Program), RedeJson.Compact.IrProgramDto);
        Assert.Contains("\"kind\":\"operable\",\"contexts\":[{\"kind\":\"as\"", json);
    }

    [Fact]
    public void Very_long_input_is_analyzed_without_crashing_or_slowing_down()
    {
        const int Count = 20_000;
        var chain = string.Join('\n', Enumerable.Range(0, Count).Select(i => $"R{i} :: R{i + 1} : record x."));

        Assert.Empty(Analyze($"{chain}\nR{Count} :: Num : record x.").Diagnostics);
        Assert.Equal(["RL2007"], Codes(Analyze($"{chain}\nR{Count} :: R0 : record x.")));
        Assert.Equal(["RL1001"], Codes(Analyze("A :: Num : context x " + string.Concat(Enumerable.Repeat("1 word ", Count)) + ".")));
    }

    [Theory]
    [InlineData("evaluate \"Hello as Console Message.")]
    [InlineData("evaluate <\"Hello as Console Message>.")]
    public void An_unclosed_string_is_one_error(string statement) =>
        Assert.Equal(["RL0002"], Codes(Analyze($"Start :: operation when initialized? {statement}\nNext :: a String : context.")));

    [Fact]
    public void Evaluates_input_contexts()
    {
        var result = Analyze("""
            Visitor :: a String : context.
            Split :: Visitor with Console Message : operation <the guest, b>?
                evaluate the guest, evaluate <b, the  guest>.
            """);

        Assert.Empty(result.Diagnostics);
        var split = Operation(result, "Split");
        var guest = Assert.IsType<IrInput>(Assert.IsType<IrEvaluate>(split.Body[0]).Target);
        Assert.Equal(("the guest", "$app:Visitor"), (guest.Name, guest.Type.Name));
        var together = Assert.IsType<IrOperable>(Assert.IsType<IrEvaluate>(split.Body[1]).Target);
        Assert.Equal(["b", "the guest"], together.Contexts.Select(c => Assert.IsType<IrInput>(c).Name));

        var json = JsonSerializer.Serialize(ContractMapper.ToDto(result.Program), RedeJson.Compact.IrProgramDto);
        Assert.Contains("\"target\":{\"kind\":\"input\",\"name\":\"the guest\",\"type\":\"$app:Visitor\"", json);
    }

    [Theory]
    [InlineData("Show :: a Console Message : operation <m>? evaluate n.", "RL2014")]
    [InlineData("Show :: a Console Message : operation <m>? evaluate M.", "RL2014")]
    [InlineData("Show :: a Console Message : operation <m, n>? evaluate n.", "RL2002")]
    [InlineData("Show :: a Console Message : operation <m>? evaluate m", "RL1001")]
    [InlineData("Show :: a Console Message : operation <m>? evaluate\nNext :: a String : context.", "RL1009")]
    [InlineData("Show :: a Console Message : operation <m>? evaluate m\nNext :: a String : context.", "RL1001")]
    public void Reports_mistakes_with_input_contexts_once(string source, params string[] codes) =>
        Assert.Equal(codes, Analyze(source).Diagnostics.Select(d => d.Code));

    [Fact]
    public void One_context_in_angle_brackets_is_that_context()
    {
        var result = Analyze("Start :: operation when initialized? evaluate <\"Hello\" as Console Message>.");

        Assert.Empty(result.Diagnostics);
        Assert.IsType<IrAs>(Assert.IsType<IrEvaluate>(Assert.Single(Operation(result, "Start").Body)).Target);
    }

    [Fact]
    public void Each_value_evaluated_together_must_be_a_context()
    {
        var result = Analyze("Start :: operation when initialized? evaluate <\"a\", \"b\" as Console Message, \"c\">.");

        Assert.Equal(["RL2012", "RL2012"], Codes(result));
    }

    [Fact]
    public void When_initialized_can_be_repeated_on_separate_lines()
    {
        var result = Analyze("Start :: operation\n    when initialized,\n    when initialized?\n    evaluate \"a\" as Console Message.");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void A_context_can_be_declared_without_a_description()
    {
        var result = Analyze("Log Settings :: context.");

        Assert.Empty(result.Diagnostics);
        var settings = result.Program.Contexts.Single(c => c.Id.Name == "Log Settings");
        Assert.Equal("", settings.Description);
        Assert.Empty(settings.Fields);
    }

    [Fact]
    public void Strings_can_stand_in_as_defaults()
    {
        var result = Analyze("Greeting :: a String : context text[\"Hello\"].\nBad :: a String : context text[5].");

        Assert.Equal(["RL2006"], Codes(result));
        var field = Assert.Single(result.Program.Contexts.Single(c => c.Id.Name == "Greeting").Fields);
        Assert.Equal(("Hello", true), (field.Default!.Value, field.IsDefaultExplicit));
    }
}
