using System.Globalization;
using System.Text;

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
            builder.Append("  capability ").Append(capability.Id).Append('@').Append(capability.Version);
            if (capability.Alias is { } alias)
            {
                builder.Append(" as ").Append(alias);
            }

            builder.AppendLine();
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
                builder.Append("    ").AppendLine(qualification switch
                {
                    IrWhenInitialized => "when initialized",
                    _ => qualification.GetType().Name,
                });
            }

            foreach (var ordering in operation.Ordering)
            {
                builder.Append("    ").Append(ordering.Relation.ToString().ToLowerInvariant())
                    .Append(' ').AppendLine(ordering.Operation.ToString());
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

        foreach (var behavior in program.Behaviors)
        {
            builder.Append("  behavior ").AppendLine(behavior.Id.ToString());
            foreach (var operation in behavior.Operations)
            {
                builder.Append("    operation ").AppendLine(operation.ToString());
            }
        }

        foreach (var composition in program.Compositions)
        {
            builder.Append("  composition ").AppendLine(composition.Id.ToString());
            foreach (var context in composition.Contexts)
            {
                builder.Append("    context ").AppendLine(context.ToString());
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
            case IrExpressionStatement expressionStatement:
                PrintExpression(builder, expressionStatement.Expression, depth);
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
            case IrContextInstance instance:
                builder.Append("new ").AppendLine(instance.Context.ToString());
                foreach (var field in instance.Fields)
                {
                    Indent(builder, depth + 1).Append(field.Name).AppendLine(" =");
                    PrintExpression(builder, field.Value, depth + 2);
                }

                break;
            case IrContextTypeReference reference:
                builder.Append("context ").AppendLine(reference.Context.ToString());
                break;
            case IrFieldAccess access:
                builder.Append("field ").Append(access.Field).Append(" : ").AppendLine(access.Type.ToString());
                PrintExpression(builder, access.Target, depth + 1);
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

    internal static string FormatLiteral(object value) => value switch
    {
        string text => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"",
        bool boolean => boolean ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static StringBuilder Indent(StringBuilder builder, int depth) => builder.Append(' ', depth * 2);
}
