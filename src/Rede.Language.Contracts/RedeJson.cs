using System.Text.Json;
using System.Text.Json.Serialization;
using Rede.Language.Contracts.Analysis;
using Rede.Language.Contracts.Capabilities;
using Rede.Language.Contracts.Ir;
using Rede.Language.Contracts.Projects;
using Rede.Language.Contracts.Protocol;
using Rede.Language.Contracts.Tooling;

namespace Rede.Language.Contracts;

/// <summary>Source-generated (Native AOT safe) JSON metadata for every contract type.</summary>
/// <remarks>
/// Convention for contract types: optional properties with a default value must use <c>{ get; set; } = default</c>,
/// not <c>init</c>. The source generator assigns <c>default</c> to init-only properties absent from the JSON,
/// silently discarding the initializer. Required members and nullable members without defaults may use <c>init</c>.
/// </remarks>
[JsonSerializable(typeof(AnalyzeResultDto))]
[JsonSerializable(typeof(IrProgramDto))]
[JsonSerializable(typeof(CapabilityPackageManifestDto))]
[JsonSerializable(typeof(ProjectManifestDto))]
[JsonSerializable(typeof(ToolInfoDto))]
[JsonSerializable(typeof(ReleaseIndexDto))]
[JsonSerializable(typeof(JsonRpcRequest))]
[JsonSerializable(typeof(JsonRpcSuccessResponse))]
[JsonSerializable(typeof(JsonRpcErrorResponse))]
[JsonSerializable(typeof(InitializeParams))]
[JsonSerializable(typeof(InitializeResult))]
[JsonSerializable(typeof(AnalyzeParams))]
[JsonSerializable(typeof(JsonElement))]
public sealed partial class RedeJsonContext : JsonSerializerContext;

/// <summary>Shared serializer configurations. All contract JSON is camelCase and omits null properties.</summary>
public static class RedeJson
{
    /// <summary>Indented output, for files and human-facing CLI output.</summary>
    public static RedeJsonContext Indented { get; } = new(CreateOptions(indented: true));

    /// <summary>Compact output, for the server protocol.</summary>
    public static RedeJsonContext Compact { get; } = new(CreateOptions(indented: false));

    /// <summary>Values can be deep inside each other, and the default of 64 would refuse some of them.</summary>
    private const int MaxDepth = 1000;

    private static JsonSerializerOptions CreateOptions(bool indented) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        AllowOutOfOrderMetadataProperties = true,
        WriteIndented = indented,
        MaxDepth = MaxDepth,
    };
}
