using System.Text.Json;
using System.Text.Json.Serialization;
using Rede.Language.Contracts.Tooling;

namespace Rede.Language.Contracts.Protocol;

// JSON-RPC 2.0 over stdio with LSP-style framing ("Content-Length: N\r\n\r\n" + UTF-8 body).

/// <summary>Method names understood by <c>rede-lang server</c>.</summary>
public static class ProtocolMethods
{
    /// <summary>Request. Negotiates the protocol version; must be the first request.</summary>
    public const string Initialize = "initialize";

    /// <summary>Request. Analyzes the given documents with the given capabilities.</summary>
    public const string Analyze = "rede/analyze";

    /// <summary>Request. Prepares the server to exit; no further requests are accepted.</summary>
    public const string Shutdown = "shutdown";

    /// <summary>Notification. Ends the process (exit code 0 if shutdown was requested first, otherwise 1).</summary>
    public const string Exit = "exit";
}

public static class JsonRpcErrorCodes
{
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;
    public const int ServerNotInitialized = -32002;
    public const int UnsupportedProtocolVersion = -32001;
}

public sealed record JsonRpcRequest
{
    public string? Jsonrpc { get; init; }

    /// <summary>Request id; absent for notifications.</summary>
    public JsonElement? Id { get; init; }

    public string? Method { get; init; }
    public JsonElement? Params { get; init; }
}

public sealed record JsonRpcSuccessResponse
{
    public string Jsonrpc { get; set; } = "2.0";

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public JsonElement? Id { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public JsonElement? Result { get; init; }
}

public sealed record JsonRpcErrorResponse
{
    public string Jsonrpc { get; set; } = "2.0";

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public JsonElement? Id { get; init; }

    public required JsonRpcError Error { get; init; }
}

public sealed record JsonRpcError
{
    public required int Code { get; init; }
    public required string Message { get; init; }
}

public sealed record InitializeParams
{
    /// <summary>Protocol versions the client can speak. The server picks the highest common version.</summary>
    public IReadOnlyList<int> ProtocolVersions { get; set; } = [];

    public string? ClientName { get; init; }
    public string? ClientVersion { get; init; }
}

public sealed record InitializeResult
{
    public required int ProtocolVersion { get; init; }
    public required ToolInfoDto Tool { get; init; }
}

public sealed record AnalyzeParams
{
    public IReadOnlyList<SourceDocumentDto> Documents { get; set; } = [];

    /// <summary>
    /// Capabilities that are part of the program, already resolved by the client, with their Rede
    /// declaration sources inline. How packages are imported, stored or generated is up to the client.
    /// </summary>
    public IReadOnlyList<CapabilityPackageDto> Capabilities { get; set; } = [];

    /// <summary>Language version, or null/"latest" for the latest supported.</summary>
    public string? LanguageVersion { get; init; }

    /// <summary>Whether to include the IR in the result. Diagnostics are always returned.</summary>
    public bool IncludeIr { get; set; } = true;
}

public sealed record SourceDocumentDto
{
    public required string Path { get; init; }
    public required string Text { get; init; }
}

/// <summary>
/// A capability as the language sees it, and the language's whole contract for capabilities: an opaque
/// identity and Rede declaration sources. Document paths are display names only (they may be cache
/// locations or virtual names chosen by the client).
/// </summary>
public sealed record CapabilityPackageDto
{
    /// <summary>Capability identity, as defined by its package ecosystem (opaque; must be non-empty).</summary>
    public required string Id { get; init; }

    /// <summary>Capability version, as defined by its package ecosystem (opaque; must be non-empty).</summary>
    public required string Version { get; init; }

    /// <summary>
    /// The Rede language version the declarations are written in, e.g. <c>0.1.0</c>, whatever version the program uses.
    /// Null means the program's.
    /// </summary>
    public string? LanguageVersion { get; init; }

    public IReadOnlyList<SourceDocumentDto> Documents { get; set; } = [];
}
