using System.Globalization;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts.Analysis;
using Rede.Language.Contracts.Diagnostics;
using Rede.Language.Contracts.Ir;
using Rede.Language.Contracts.Protocol;
using Rede.Language.Diagnostics;
using Rede.Language.Ir;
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
            .. parameters.Capabilities.Select(c => new CapabilityPackage(c.Id, c.Version, [.. c.Documents.Select(ToSourceText)])),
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
        Capabilities = [.. program.Capabilities.Select(c => new IrCapabilityDto { Id = c.Id, Version = c.Version, Alias = c.Alias })],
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
                Parameters =
                [
                    .. o.Parameters.Select(p => new IrParameterDto
                    {
                        Name = p.Name,
                        Type = p.Type.Name,
                        Location = ToDtoOrNull(p.Location),
                        TypeLocation = ToDtoOrNull(p.TypeLocation),
                    }),
                ],
                Qualifications =
                [
                    .. o.Qualifications.Select(q => q switch
                    {
                        IrWhenInitialized => (IrQualificationDto)new IrWhenInitializedDto { Location = ToDtoOrNull(q.Location) },
                        _ => throw new InvalidOperationException($"No contract mapping for {q.GetType().Name}."),
                    }),
                ],
                Ordering =
                [
                    .. o.Ordering.Select(r => new IrOrderingDto
                    {
                        Relation = r.Relation == IrOrderingRelation.Before ? "before" : "after",
                        Operation = r.Operation.ToString(),
                    }),
                ],
                IsExternal = o.IsExternal,
                Body = [.. o.Body.Select(ToDto)],
                DependsOn = [.. o.DependsOn.Select(id => id.ToString())],
                Location = ToDtoOrNull(o.Location),
            }),
        ],
        Behaviors =
        [
            .. program.Behaviors.Select(b => new IrBehaviorDto
            {
                Id = b.Id.ToString(),
                Name = b.Id.Name,
                Origin = b.Id.Origin.ToString(),
                Operations = [.. b.Operations.Select(id => id.ToString())],
                Location = ToDtoOrNull(b.Location),
            }),
        ],
        Compositions =
        [
            .. program.Compositions.Select(c => new IrCompositionDto
            {
                Id = c.Id.ToString(),
                Name = c.Id.Name,
                Origin = c.Id.Origin.ToString(),
                Contexts = [.. c.Contexts.Select(id => id.ToString())],
                Location = ToDtoOrNull(c.Location),
            }),
        ],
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
        DependsOn = [.. type.DependsOn.Select(id => id.ToString())],
        Location = ToDtoOrNull(type.Location),
    };

    private static IrStatementDto ToDto(IrStatement statement) => statement switch
    {
        IrEvaluate evaluate => new IrEvaluateStatementDto
        {
            Target = ToDto(evaluate.Target),
            Location = ToDtoOrNull(evaluate.Location),
        },
        IrExpressionStatement expressionStatement => new IrExpressionStatementDto
        {
            Expression = ToDto(expressionStatement.Expression),
            Location = ToDtoOrNull(expressionStatement.Location),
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
                bool boolean => boolean ? "true" : "false",
                decimal number => number.ToString(CultureInfo.InvariantCulture),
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
        IrContextInstance instance => new IrContextInstanceDto
        {
            Type = instance.Type.Name,
            Context = instance.Context.ToString(),
            Fields = [.. instance.Fields.Select(f => new IrFieldValueDto { Name = f.Name, Value = ToDto(f.Value) })],
            Location = ToDtoOrNull(instance.Location),
        },
        IrContextTypeReference reference => new IrContextTypeReferenceDto
        {
            Type = reference.Type.Name,
            Context = reference.Context.ToString(),
            Location = ToDtoOrNull(reference.Location),
        },
        IrFieldAccess access => new IrFieldAccessDto
        {
            Type = access.Type.Name,
            Target = ToDto(access.Target),
            Field = access.Field,
            Location = ToDtoOrNull(access.Location),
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
