using System.Globalization;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts.Analysis;
using Rede.Language.Contracts.Diagnostics;
using Rede.Language.Contracts.Ir;
using Rede.Language.Contracts.Protocol;
using Rede.Language.Diagnostics;
using Rede.Language.Ir;
using Rede.Language.Semantics;
using Rede.Language.Text;

namespace Rede.Language.Export;

/// <summary>
/// Maps between the library's in-memory model and the wire contracts (Rede.Language.Contracts).
/// This is the only place the two meet, so either side can evolve while the mapping keeps the contract stable.
/// </summary>
public static class ContractMapper
{
    public static AnalysisInput ToAnalysisInput(AnalyzeParams parameters) => new()
    {
        Documents = [.. parameters.Documents.Select(ToSourceText)],
        Capabilities =
        [
            .. parameters.Capabilities.Select(c => new CapabilityPackage(c.Id, c.Version, [.. c.Documents.Select(ToSourceText)])
            {
                LanguageVersion = c.LanguageVersion,
            }),
        ],
        Options = new AnalysisOptions { LanguageVersion = parameters.LanguageVersion },
    };

    private static SourceText ToSourceText(SourceDocumentDto document) => SourceText.From(document.Text, document.Path);

    public static AnalyzeResultDto ToDto(AnalysisResult result, bool includeIr) => new()
    {
        Success = !result.HasErrors,
        Diagnostics = [.. result.Diagnostics.Select(ToDto)],
        Ir = includeIr ? ToDto(result.Program) : null,
    };

    public static DiagnosticDto ToDto(Diagnostic diagnostic) => new()
    {
        Code = diagnostic.Code,
        Severity = diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => DiagnosticSeverityNames.Error,
            DiagnosticSeverity.Warning => DiagnosticSeverityNames.Warning,
            _ => DiagnosticSeverityNames.Info,
        },
        Message = diagnostic.Message,
        Location = diagnostic.Location is { } location ? ToDto(location) : null,
    };

    public static LocationDto ToDto(SourceLocation location)
    {
        var start = location.Start;
        var end = location.End;
        return new LocationDto
        {
            Path = location.Path,
            Start = location.Span.Start,
            Length = location.Span.Length,
            StartLine = start.Line + 1,
            StartColumn = start.Column + 1,
            EndLine = end.Line + 1,
            EndColumn = end.Column + 1,
        };
    }

    public static IrProgramDto ToDto(IrProgram program) => new()
    {
        LanguageVersion = program.LanguageVersion.ToString(),
        IsComplete = program.IsComplete,
        Capabilities = [.. program.Capabilities.Select(c => new IrCapabilityDto { Id = c.Id, Version = c.Version })],
        Documents = [.. program.Documents.Select(d => new IrDocumentDto { Path = d.Path, Origin = d.Origin.ToString() })],
        Contexts = [.. program.Contexts.Select(ToDto)],
        Records = [.. program.Records.Select(ToDto)],
        Operations =
        [
            .. program.Operations.Select(o => new IrOperationDto
            {
                Id = o.Id.ToString(),
                Name = o.Id.Name,
                Origin = o.Id.Origin.ToString(),
                Description = o.Description,
                Parameters = [.. o.Parameters.Select(ToDto)],
                Qualifications =
                [
                    .. o.Qualifications.Select(q => q switch
                    {
                        IrWhenInitialized => (IrQualificationDto)new IrWhenInitializedDto { Location = ToDtoOrNull(q.Location) },
                        IrCondition condition => ToDto(condition),
                        IrHolds holds => new IrHoldsDto { Value = ToDto(holds.Value), Location = ToDtoOrNull(q.Location) },
                        IrVerify verify => new IrVerifyDto { Value = ToDto(verify.Value), Location = ToDtoOrNull(q.Location) },
                        IrDefault => new IrDefaultDto { Location = ToDtoOrNull(q.Location) },
                        IrChildOf child => new IrChildOfDto { Operation = child.Parent.ToString(), Location = ToDtoOrNull(q.Location) },
                        IrDependence { IsNegated: false } with => new IrWithDto { Operation = with.Operation.ToString(), Location = ToDtoOrNull(q.Location) },
                        IrDependence without => new IrWithoutDto { Operation = without.Operation.ToString(), Location = ToDtoOrNull(q.Location) },
                        _ => throw new InvalidOperationException($"No contract mapping for {q.GetType().Name}."),
                    }),
                ],
                Ordering =
                [
                    .. o.Ordering.Select(r => new IrOrderingDto
                    {
                        Relation = r.Relation switch
                        {
                            IrOrderingRelation.Before => "before",
                            IrOrderingRelation.After => "after",
                            IrOrderingRelation.BeforeAll => "beforeAll",
                            IrOrderingRelation.AfterAll => "afterAll",
                            _ => throw new InvalidOperationException($"No contract mapping for {r.Relation}."),
                        },
                        Operation = r.Operation?.ToString(),
                        Location = ToDtoOrNull(r.Location),
                    }),
                ],
                IsExternal = o.IsExternal,
                Body = [.. o.Body.Select(ToDto)],
                DependsOn = [.. o.DependsOn.Select(id => id.ToString())],
                Location = ToDtoOrNull(o.Location),
            }),
        ],
    };

    private static IrParameterDto ToDto(IrParameter parameter) => new()
    {
        Name = parameter.Name,
        Type = parameter.Type.Name,
        Location = ToDtoOrNull(parameter.Location),
        TypeLocation = ToDtoOrNull(parameter.TypeLocation),
    };

    private static IrDataTypeDto ToDto(IrDataType type) => new()
    {
        Id = type.Id.ToString(),
        Name = type.Id.Name,
        Origin = type.Id.Origin.ToString(),
        Description = type.Description,
        Fields =
        [
            .. type.Fields.Select(f => new IrFieldDto
            {
                Name = f.Name,
                Type = f.Type.Name,
                IsPrimary = f.IsPrimary,
                Default = f.Default is null ? null : (IrLiteralDto)ToDto(f.Default),
                IsDefaultExplicit = f.IsDefaultExplicit,
                Location = ToDtoOrNull(f.Location),
                TypeLocation = ToDtoOrNull(f.TypeLocation),
            }),
        ],
        Always = type.Rules.IsEmpty ? null : [.. type.Rules.Select(r => new IrRuleDto { Value = ToDto(r.Value), Location = ToDtoOrNull(r.Location) })],
        Qualifiers = type.Qualifiers.IsEmpty ? null :
        [
            .. type.Qualifiers.Select(q => new IrQualifierDto
            {
                Phrase = q.Phrase,
                Parameters = [.. q.Parameters.Select(ToDto)],
                Value = ToDto(q.Value),
                Location = ToDtoOrNull(q.Location),
            }),
        ],
        DependsOn = [.. type.DependsOn.Select(id => id.ToString())],
        Location = ToDtoOrNull(type.Location),
    };

    private static string ToName(IrComparisonKind comparison) => comparison switch
    {
        IrComparisonKind.Equal => "equal",
        IrComparisonKind.Less => "less",
        IrComparisonKind.Greater => "greater",
        IrComparisonKind.LessOrEqual => "lessOrEqual",
        IrComparisonKind.GreaterOrEqual => "greaterOrEqual",
        _ => throw new InvalidOperationException($"No contract mapping for {comparison}."),
    };

    private static IrConditionDto ToDto(IrCondition condition) => new()
    {
        Negated = condition.IsNegated,
        Comparison = ToName(condition.Comparison),
        Left = ToDto(condition.Left),
        Right = ToDto(condition.Right),
        Location = ToDtoOrNull(condition.Location),
    };

    private static IrStatementDto ToDto(IrStatement statement) => statement switch
    {
        IrEvaluate evaluate => new IrEvaluateStatementDto
        {
            Target = ToDto(evaluate.Target),
            Location = ToDtoOrNull(evaluate.Location),
        },
        IrNaming naming => new IrNameStatementDto
        {
            Name = naming.Name,
            Value = ToDto(naming.Value),
            Location = ToDtoOrNull(naming.Location),
        },
        IrChange change => new IrChangeStatementDto
        {
            Changes = [.. change.Changes.Select(c => new IrDataChangeDto { Target = ToDto(c.Target), Value = ToDto(c.Value) })],
            Location = ToDtoOrNull(change.Location),
        },
        _ => throw new InvalidOperationException($"No contract mapping for {statement.GetType().Name}."),
    };

    private static IrExpressionDto ToDto(IrExpression expression) => expression switch
    {
        IrLiteral literal => new IrLiteralDto
        {
            Type = literal.Type.Name,
            Value = literal.Value switch
            {
                string text => text,
                bool boolean => boolean ? "True" : "False",
                RedeNumber number => number.Text,
                var other => Convert.ToString(other, CultureInfo.InvariantCulture) ?? string.Empty,
            },
            Location = ToDtoOrNull(literal.Location),
        },
        IrInput input => new IrInputDto
        {
            Type = input.Type.Name,
            Name = input.Name,
            Location = ToDtoOrNull(input.Location),
        },
        IrRead read => new IrReadDto
        {
            Type = read.Type.Name,
            Value = ToDto(read.Value),
            Name = read.Name,
            Location = ToDtoOrNull(read.Location),
        },
        IrNamed named => new IrNamedDto
        {
            Type = named.Type.Name,
            Name = named.Name,
            Location = ToDtoOrNull(named.Location),
        },
        IrInstance instance => new IrNewDto
        {
            Type = instance.Type.Name,
            Data = [.. instance.Data.Select(d => new IrGivenDataDto { Name = d.Name, Value = ToDto(d.Value) })],
            Location = ToDtoOrNull(instance.Location),
        },
        IrOperator operation => new IrOperatorDto
        {
            Type = operation.Type.Name,
            Operator = operation.Operator switch
            {
                IrOperatorKind.Add => "add",
                IrOperatorKind.Subtract => "subtract",
                IrOperatorKind.Multiply => "multiply",
                IrOperatorKind.Divide => "divide",
                IrOperatorKind.Remainder => "remainder",
                IrOperatorKind.Join => "join",
                _ => throw new InvalidOperationException($"Unmapped operator '{operation.Operator}'."),
            },
            Left = ToDto(operation.Left),
            Right = ToDto(operation.Right),
            Location = ToDtoOrNull(operation.Location),
        },
        IrNegative negative => new IrNegativeDto
        {
            Type = negative.Type.Name,
            Value = ToDto(negative.Value),
            Location = ToDtoOrNull(negative.Location),
        },
        IrComparison comparison => new IrComparisonDto
        {
            Type = comparison.Type.Name,
            Comparison = ToName(comparison.Comparison),
            Left = ToDto(comparison.Left),
            Right = ToDto(comparison.Right),
            Location = ToDtoOrNull(comparison.Location),
        },
        IrNot not => new IrNotDto
        {
            Type = not.Type.Name,
            Value = ToDto(not.Value),
            Location = ToDtoOrNull(not.Location),
        },
        IrLogic logic => new IrLogicDto
        {
            Type = logic.Type.Name,
            Operator = logic.IsOr ? "or" : "and",
            Left = ToDto(logic.Left),
            Right = ToDto(logic.Right),
            Location = ToDtoOrNull(logic.Location),
        },
        IrThis => new IrThisDto { Type = expression.Type.Name, Location = ToDtoOrNull(expression.Location) },
        IrQualifierUse use => new IrQualifierUseDto
        {
            Type = use.Type.Name,
            DataType = use.DataType.ToString(),
            Phrase = use.Phrase,
            Value = ToDto(use.Value),
            Arguments = [.. use.Arguments.Select(ToDto)],
            Location = ToDtoOrNull(use.Location),
        },
        IrConvert convert => new IrConvertDto
        {
            Type = convert.Type.Name,
            Value = ToDto(convert.Value),
            Location = ToDtoOrNull(convert.Location),
        },
        IrText text => new IrTextDto
        {
            Type = text.Type.Name,
            Parts = [.. text.Parts.Select(ToDto)],
            Location = ToDtoOrNull(text.Location),
        },
        IrAs asExpression => new IrAsDto
        {
            Type = asExpression.Type.Name,
            Value = ToDto(asExpression.Value),
            Context = asExpression.Context.ToString(),
            Location = ToDtoOrNull(asExpression.Location),
        },
        IrOperable operable => new IrOperableDto
        {
            Type = operable.Type.Name,
            Contexts = [.. operable.Contexts.Select(ToDto)],
            Location = ToDtoOrNull(operable.Location),
        },
        IrErrorExpression error => new IrErrorExpressionDto
        {
            Type = error.Type.Name,
            Location = ToDtoOrNull(error.Location),
        },
        _ => throw new InvalidOperationException($"No contract mapping for {expression.GetType().Name}."),
    };

    private static LocationDto? ToDtoOrNull(SourceLocation? location) => location is null ? null : ToDto(location);
}
