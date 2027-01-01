using Rede.Language.Analysis;
using Rede.Language.Lexing;
using Rede.Language.Syntax;
using Rede.Language.Text;

namespace Rede.Language.Tests;

public class ParserTests
{
    private static string[] Codes(SyntaxTree tree) => [.. tree.Diagnostics.Select(d => d.Code)];

    [Theory]
    [InlineData("Some Num :: Num : context.")]
    [InlineData("Position :: a 2D location represented by Num and Num : context x, y.")]
    [InlineData("Position :: Num, Num : context x, y.")]
    [InlineData("Some Num :: Num : context itself[-1].")]
    [InlineData("Position :: a 2D location represented by Num and Num : context x[-1], y[-1].")]
    [InlineData("Point :: Num, Num : record x, y.")]
    [InlineData("Marker :: a context with no data : context.")]
    public void Parses_declarations_without_errors(string source) =>
        Assert.Empty(SyntaxTree.Parse(source).Diagnostics);

    [Fact]
    public void Parses_the_parts_of_a_declaration()
    {
        var tree = SyntaxTree.Parse("Some Num :: a value, really : record itself[-1], count.");

        var declaration = Assert.IsType<DataTypeDeclarationSyntax>(Assert.Single(tree.Root.Declarations));
        Assert.Equal("Some Num", declaration.Name);
        Assert.True(declaration.IsRecord);
        Assert.Equal(["a", "value", ",", "really"], declaration.Description.Select(t => t.Text));
        Assert.Equal(2, declaration.DataNames.Length);
        Assert.True(declaration.DataNames[0].IsItself);
        Assert.Equal("-1", declaration.DataNames[0].StandIn!.ValueText);
        Assert.Equal("count", declaration.DataNames[1].Name.Text);
        Assert.Null(declaration.DataNames[1].StandIn);
        Assert.Single(declaration.Separators);
    }

    [Fact]
    public void Parses_several_declarations()
    {
        var tree = SyntaxTree.Parse("A :: Num : context.\nB :: Num : record.\n`done`");

        Assert.Empty(tree.Diagnostics);
        Assert.Equal(["A", "B"], tree.Root.Declarations.Cast<DataTypeDeclarationSyntax>().Select(d => d.Name));
    }

    [Fact]
    public void A_missing_period_does_not_swallow_the_next_declaration()
    {
        var tree = SyntaxTree.Parse("A :: Num : context x\nB :: Num : context y.");

        var diagnostic = Assert.Single(tree.Diagnostics);
        Assert.Equal("RL1001", diagnostic.Code);
        Assert.Equal((1, 21), (diagnostic.Location!.Start.Line + 1, diagnostic.Location.Start.Column + 1)); // right after 'x'
        Assert.Equal(["A", "B"], tree.Root.Declarations.Cast<DataTypeDeclarationSyntax>().Select(d => d.Name));
    }

    [Fact]
    public void Data_names_can_be_several_words()
    {
        var tree = SyntaxTree.Parse("Input User Name :: the full name of the user as a String and a String : context\n    first name, last name.");

        Assert.Empty(tree.Diagnostics);
        var declaration = Assert.IsType<DataTypeDeclarationSyntax>(Assert.Single(tree.Root.Declarations));
        Assert.Equal(["first name", "last name"], declaration.DataNames.Select(d => d.Name.Text));
    }

    [Fact]
    public void A_declaration_can_have_no_description()
    {
        var tree = SyntaxTree.Parse("Log Settings :: context.");

        Assert.Empty(tree.Diagnostics);
        var declaration = Assert.IsType<DataTypeDeclarationSyntax>(Assert.Single(tree.Root.Declarations));
        Assert.Empty(declaration.Description);
        Assert.Null(declaration.Colon);
    }

    // ---- G-OP-1 to G-OP-3, G-EVAL-1, G-VAL-1, G-VAL-2 ----

    [Fact]
    public void Parses_hello_world()
    {
        var tree = SyntaxTree.Parse("""
            Output Hello World ::
                operation when initialized?
                    evaluate "Hello World!" as Console Message.
            """);

        Assert.Empty(tree.Diagnostics);
        var operation = Assert.IsType<OperationDeclarationSyntax>(Assert.Single(tree.Root.Declarations));
        Assert.Equal("Output Hello World", operation.Name);
        Assert.Empty(operation.Description);
        Assert.Null(operation.Colon);
        Assert.Null(operation.Parameters);
        Assert.IsType<WhenInitializedSyntax>(Assert.Single(operation.Qualifications));
        Assert.True(operation.HasLogic);

        var evaluate = Assert.IsType<EvaluateStatementSyntax>(Assert.Single(operation.Statements));
        var asExpression = Assert.IsType<AsExpressionSyntax>(evaluate.Target);
        Assert.Equal("Hello World!", Assert.IsType<StringLiteralSyntax>(asExpression.Value).Value);
        Assert.Equal("Console Message", asExpression.Target.Text);
    }

    [Fact]
    public void Parses_an_operation_with_description_parameters_and_several_statements()
    {
        var tree = SyntaxTree.Parse("""
            Greet :: greets a Visitor and a Guest : operation <visitor, other guest>
                when initialized, when initialized?
                    evaluate "Hi" as Message,
                    evaluate "Bye" as Message.
            """);

        Assert.Empty(tree.Diagnostics);
        var operation = Assert.IsType<OperationDeclarationSyntax>(Assert.Single(tree.Root.Declarations));
        Assert.Equal(["greets", "a", "Visitor", "and", "a", "Guest"], operation.Description.Select(t => t.Text));
        Assert.Equal(["visitor", "other guest"], operation.Parameters!.Names.Select(n => n.Text));
        Assert.Equal(2, operation.Qualifications.Length);
        Assert.Equal(2, operation.Statements.Length);
    }

    [Theory]
    [InlineData("Wait For Visitor :: a Visitor : operation <visitor>.")]
    [InlineData("Started :: operation when initialized.")]
    public void An_operation_can_have_no_logic(string source)
    {
        var tree = SyntaxTree.Parse(source);

        Assert.Empty(tree.Diagnostics);
        var operation = Assert.IsType<OperationDeclarationSyntax>(Assert.Single(tree.Root.Declarations));
        Assert.False(operation.HasLogic);
        Assert.Empty(operation.Statements);
    }

    [Fact]
    public void Recovers_from_a_condition_without_a_comparison_and_continues()
    {
        // Since 0.3.0, 'is even' asks for a qualifier, which is for the binder to find.
        var source = SourceText.From("""
            Check :: an X : operation <x> when x is even? evaluate "even" as Message.
            Next :: operation when initialized.
            """, "main.rede");
        var tree = SyntaxTree.Parse(source, LanguageVersion.V0_2_0);

        Assert.Equal("RL1014", Assert.Single(tree.Diagnostics).Code);
        Assert.Equal(["Check", "Next"], tree.Root.Declarations.Select(d => d.Name));
    }

    [Fact]
    public void A_description_missing_its_colon_stops_at_the_next_declaration()
    {
        var tree = SyntaxTree.Parse("A :: Num context x.\nSome Num :: Num : context.");

        var diagnostic = Assert.Single(tree.Diagnostics);
        Assert.Equal("RL1001", diagnostic.Code);
        Assert.Contains("Expected ':'", diagnostic.Message);
        Assert.Equal(1, diagnostic.Location!.Start.Line + 1);
        var declarations = tree.Root.Declarations.Cast<DataTypeDeclarationSyntax>().ToList();
        Assert.Equal(["A", "Some Num"], declarations.Select(d => d.Name));
        Assert.Equal(["Num", "context", "x", "."], declarations[0].Description.Select(t => t.Text));
        Assert.Equal("Num", Assert.Single(declarations[1].Description).Text);
    }

    [Fact]
    public void A_name_is_written_on_one_line()
    {
        var tree = SyntaxTree.Parse("Stray\nSome Num :: Num : context.");

        var declarations = tree.Root.Declarations.Cast<DataTypeDeclarationSyntax>().ToList();
        Assert.Equal(["Stray", "Some Num"], declarations.Select(d => d.Name));
        Assert.Equal("RL1001", Assert.Single(tree.Diagnostics).Code); // 'Stray' has no '::'
    }

    [Theory]
    [InlineData("A Num : context.", "RL1001")]           // missing '::'
    [InlineData("A :: Num : thing.", "RL1003")]          // not 'context' or 'record'
    [InlineData("A :: Num : context , x.", "RL1004")]    // missing data name
    [InlineData("A :: Num : context x[y].", "RL1005")]   // stand-in must be a number
    [InlineData("A :: Num : context x[1.", "RL1001")]    // missing ']'
    [InlineData("A :: Num : context x 5.", "RL1001")]    // expected '.'
    [InlineData("A :: Num : widget.", "RL1003")]         // not a declaration kind
    [InlineData("A :: operation when.", "RL1007")]       // 'initialized' or a condition
    [InlineData("A :: operation when initialized? x.", "RL1008")]  // not a statement
    [InlineData("A :: operation when initialized? evaluate.", "RL1009")]  // missing value
    [InlineData("A :: operation when initialized? evaluate \"x\" as.", "RL1010")]  // missing name
    [InlineData("A :: operation <> when initialized.", "RL1010")]  // missing parameter name
    [InlineData("A :: operation x.", "RL1006")]          // not a qualification
    [InlineData("A :: operation.", "RL1011")]            // no evaluation condition
    [InlineData("A :: operation? evaluate \"x\" as B.", "RL1011")]  // the same, with logic
    [InlineData("A :: operation", "RL1011")]             // the same, at the end of the document
    [InlineData("A :: operation\nB :: Num : context.", "RL1011")]  // the same, before another declaration
    [InlineData("A :: operation when initialized? evaluate <>.", "RL1009")]  // no value between the brackets
    [InlineData("A :: operation when initialized? evaluate <\"x\" as B.", "RL1001")]  // missing '>'
    [InlineData("A :: operation when initialized? evaluate <<\"x\" as B>>.", "RL1009")]  // no nesting
    [InlineData(". A :: Num : context.", "RL1002")]      // not a declaration
    [InlineData("A :: Num", "RL1001")]                   // description never ends
    public void Reports_syntax_errors(string source, string code)
    {
        var tree = SyntaxTree.Parse(source);
        Assert.Equal(code, Codes(tree)[0]);
    }

    [Fact]
    public void Reports_one_diagnostic_per_position()
    {
        var tree = SyntaxTree.Parse("A");
        Assert.Single(tree.Diagnostics);
    }

    [Fact]
    public void Always_terminates_on_garbage()
    {
        var tree = SyntaxTree.Parse(". , ] [ - :: : 1 context record itself");
        Assert.NotEmpty(tree.Diagnostics);
    }

    [Fact]
    public void Recovers_inside_a_declaration_and_continues()
    {
        var tree = SyntaxTree.Parse("A :: Num : context x 5 6.\nB :: Num : context y.");

        Assert.Equal(["RL1001"], Codes(tree));
        var declarations = tree.Root.Declarations.Cast<DataTypeDeclarationSyntax>().ToList();
        Assert.Equal(["A", "B"], declarations.Select(d => d.Name));
        Assert.False(declarations[0].Period.IsMissing);
        Assert.Equal(TokenKind.Period, declarations[1].Period.Kind);
    }
}
