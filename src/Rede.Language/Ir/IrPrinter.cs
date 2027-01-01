using System.Globalization;
using System.Text;
using Rede.Language.Semantics;

namespace Rede.Language.Ir;

/// <summary>
/// Renders the IR as an indented, human-readable tree. Used by <c>rede-lang analyze --format text</c>
/// and by the conformance tests' expected-output files, so keep the format stable and deterministic.
/// </summary>
public static class IrPrinter
{
    public static string Print(IrProgram program)
    {
        var builder = new StringBuilder();
        builder.Append("program (language ").Append(program.LanguageVersion)
            .Append(", ").Append(program.IsComplete ? "complete" : "partial").AppendLine(")");

        foreach (var capability in program.Capabilities)
        {
            builder.Append("  capability ").Append(capability.Id).Append('@').AppendLine(capability.Version);
        }

        foreach (var document in program.Documents)
        {
            builder.Append("  document ").Append(document.Path).Append(" (").Append(document.Origin).AppendLine(")");
        }

        foreach (var type in program.Contexts.Concat(program.Records))
        {
            builder.Append("  ").Append(type.Kind == IrDataTypeKind.Context ? "context " : "record ")
                .Append(type.Id.ToString()).Append(' ').AppendLine(FormatLiteral(type.Description));
            if (!type.DependsOn.IsEmpty)
            {
                builder.Append("    depends on ").AppendLine(string.Join(", ", type.DependsOn));
            }

            foreach (var field in type.Fields)
            {
                builder.Append("    field ").Append(field.Name).Append(" : ").Append(field.Type);
                if (field.IsPrimary)
                {
                    builder.Append(" (primary)");
                }

                if (field.Type.IsError)
                {
                    builder.AppendLine();
                    continue;
                }

                builder.Append(", default ");
                if (field.Default is { } value)
                {
                    builder.Append(FormatLiteral(value.Value)).Append(field.IsDefaultExplicit ? " (stand-in)" : "");
                }
                else
                {
                    builder.Append("from ").Append(field.Type);
                }

                builder.AppendLine();
            }

            foreach (var qualifier in type.Qualifiers)
            {
                builder.Append("    qualifier ").AppendLine(FormatLiteral(qualifier.Phrase));
                foreach (var parameter in qualifier.Parameters)
                {
                    builder.Append("      parameter ").Append(parameter.Name).Append(" : ").AppendLine(parameter.Type.ToString());
                }

                PrintExpression(builder, qualifier.Value, 3);
            }

            foreach (var rule in type.Rules)
            {
                builder.AppendLine("    always");
                PrintExpression(builder, rule.Value, 3);
            }
        }

        foreach (var operation in program.Operations)
        {
            builder.Append("  operation ").Append(operation.Id.ToString());
            if (operation.Description.Length > 0)
            {
                builder.Append(' ').Append(FormatLiteral(operation.Description));
            }

            if (operation.IsExternal)
            {
                builder.Append(" (external)");
            }

            builder.AppendLine();
            if (!operation.DependsOn.IsEmpty)
            {
                builder.Append("    depends on ").AppendLine(string.Join(", ", operation.DependsOn));
            }

            foreach (var parameter in operation.Parameters)
            {
                builder.Append("    parameter ").Append(parameter.Name).Append(" : ").AppendLine(parameter.Type.ToString());
            }

            foreach (var qualification in operation.Qualifications)
            {
                if (qualification is IrCondition condition)
                {
                    builder.Append(condition.IsNegated ? "    when not " : "    when ").AppendLine(Words(condition.Comparison));
                    PrintExpression(builder, condition.Left, 3);
                    PrintExpression(builder, condition.Right, 3);
                    continue;
                }

                if (qualification is IrVerify verify)
                {
                    builder.AppendLine("    verify");
                    PrintExpression(builder, verify.Value, 3);
                    continue;
                }

                if (qualification is IrHolds holds)
                {
                    builder.AppendLine("    when");
                    PrintExpression(builder, holds.Value, 3);
                    continue;
                }

                builder.Append("    ").AppendLine(qualification switch
                {
                    IrWhenInitialized => "when initialized",
                    IrDefault => "default",
                    IrChildOf child => $"child of {child.Parent}",
                    IrDependence dependence => $"{(dependence.IsNegated ? "without" : "with")} {dependence.Operation}",
                    _ => qualification.GetType().Name,
                });
            }

            foreach (var ordering in operation.Ordering)
            {
                builder.Append(ordering.Relation is IrOrderingRelation.Before or IrOrderingRelation.BeforeAll ? "    before " : "    after ")
                    .AppendLine(ordering.Operation?.ToString() ?? "all");
            }

            if (!operation.Body.IsEmpty)
            {
                builder.AppendLine("    body");
                foreach (var statement in operation.Body)
                {
                    PrintStatement(builder, statement, 3);
                }
            }
        }

        return builder.ToString();
    }

    private static void PrintStatement(StringBuilder builder, IrStatement statement, int depth)
    {
        switch (statement)
        {
            case IrEvaluate evaluate:
                Indent(builder, depth).AppendLine("evaluate");
                PrintExpression(builder, evaluate.Target, depth + 1);
                break;
            case IrNaming naming:
                Indent(builder, depth).Append("name ").AppendLine(naming.Name);
                PrintExpression(builder, naming.Value, depth + 1);
                break;
            case IrChange change:
                Indent(builder, depth).AppendLine("change");
                foreach (var (target, value) in change.Changes)
                {
                    PrintExpression(builder, target, depth + 1);
                    PrintExpression(builder, value, depth + 1);
                }

                break;
            default:
                Indent(builder, depth).AppendLine(statement.GetType().Name);
                break;
        }
    }

    private static void PrintExpression(StringBuilder builder, IrExpression expression, int depth)
    {
        Indent(builder, depth);
        switch (expression)
        {
            case IrLiteral literal:
                builder.Append("literal ").Append(literal.Type).Append(' ').AppendLine(FormatLiteral(literal.Value));
                break;
            case IrInput input:
                builder.Append("input ").Append(input.Name).Append(" : ").AppendLine(input.Type.ToString());
                break;
            case IrRead read:
                builder.Append("read ").Append(read.Name).Append(" : ").AppendLine(read.Type.ToString());
                PrintExpression(builder, read.Value, depth + 1);
                break;
            case IrNamed named:
                builder.Append("named ").Append(named.Name).Append(" : ").AppendLine(named.Type.ToString());
                break;
            case IrInstance instance:
                builder.Append("new ").AppendLine(instance.Type.ToString());
                foreach (var (name, value) in instance.Data)
                {
                    Indent(builder, depth + 1).AppendLine(name);
                    PrintExpression(builder, value, depth + 2);
                }

                break;
            case IrOperator operation:
                builder.Append("operator ").Append(operation.Operator.ToString().ToLowerInvariant()).Append(" : ").AppendLine(operation.Type.ToString());
                PrintExpression(builder, operation.Left, depth + 1);
                PrintExpression(builder, operation.Right, depth + 1);
                break;
            case IrNegative negative:
                builder.Append("negative : ").AppendLine(negative.Type.ToString());
                PrintExpression(builder, negative.Value, depth + 1);
                break;
            case IrComparison comparison:
                builder.AppendLine(Words(comparison.Comparison));
                PrintExpression(builder, comparison.Left, depth + 1);
                PrintExpression(builder, comparison.Right, depth + 1);
                break;
            case IrNot not:
                builder.AppendLine("not");
                PrintExpression(builder, not.Value, depth + 1);
                break;
            case IrLogic logic:
                builder.AppendLine(logic.IsOr ? "or" : "and");
                PrintExpression(builder, logic.Left, depth + 1);
                PrintExpression(builder, logic.Right, depth + 1);
                break;
            case IrThis:
                builder.Append("this : ").AppendLine(expression.Type.ToString());
                break;
            case IrQualifierUse use:
                builder.Append("qualifier ").Append(FormatLiteral(use.Phrase)).Append(" of ").AppendLine(use.DataType.ToString());
                PrintExpression(builder, use.Value, depth + 1);
                foreach (var argument in use.Arguments)
                {
                    PrintExpression(builder, argument, depth + 1);
                }

                break;
            case IrConvert convert:
                builder.Append("convert : ").AppendLine(convert.Type.ToString());
                PrintExpression(builder, convert.Value, depth + 1);
                break;
            case IrText text:
                builder.AppendLine("text");
                foreach (var part in text.Parts)
                {
                    PrintExpression(builder, part, depth + 1);
                }

                break;
            case IrAs asExpression:
                builder.Append("as ").AppendLine(asExpression.Context.ToString());
                PrintExpression(builder, asExpression.Value, depth + 1);
                break;
            case IrOperable operable:
                builder.AppendLine("together");
                foreach (var context in operable.Contexts)
                {
                    PrintExpression(builder, context, depth + 1);
                }

                break;
            case IrErrorExpression:
                builder.AppendLine("error");
                break;
            default:
                builder.AppendLine(expression.GetType().Name);
                break;
        }
    }

    private static string Words(IrComparisonKind comparison) => comparison switch
    {
        IrComparisonKind.LessOrEqual => "less or equal",
        IrComparisonKind.GreaterOrEqual => "greater or equal",
        _ => comparison.ToString().ToLowerInvariant(),
    };

    internal static string FormatLiteral(object value) => value switch
    {
        string text => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"",
        bool boolean => boolean ? "True" : "False",
        RedeNumber number => number.Text,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static StringBuilder Indent(StringBuilder builder, int depth) => builder.Append(' ', depth * 2);
}
