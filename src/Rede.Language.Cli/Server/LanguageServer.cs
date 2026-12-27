using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Contracts;
using Rede.Language.Contracts.Protocol;
using Rede.Language.Export;

namespace Rede.Language.Cli.Server;

/// <summary>
/// The long-running JSON-RPC 2.0 server (<c>rede-lang server --stdio</c>) that a client keeps open per project.
/// Lifecycle: <c>initialize</c> (version handshake) → any number of <c>rede/analyze</c> → <c>shutdown</c> → <c>exit</c>.
/// Requests are handled one at a time. stdout carries only protocol messages; logs go to stderr.
/// </summary>
public sealed class LanguageServer(Stream input, Stream output, TextWriter log)
{
    private static readonly JsonElement JsonNull = JsonElement.Parse("null");

    private bool _initialized;
    private bool _shutdownRequested;
    private bool _exitRequested;

    /// <summary>Runs until <c>exit</c> or end of input. Returns 0 if shutdown preceded exit, otherwise 1.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var reader = new MessageReader(input);
        var writer = new MessageWriter(output);

        try
        {
            while (!_exitRequested)
            {
                var body = await reader.ReadAsync(cancellationToken);
                if (body is null)
                {
                    break;
                }

                if (Handle(body) is { } response)
                {
                    await writer.WriteAsync(response, cancellationToken);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            await log.WriteLineAsync($"rede-lang server: {ex.Message}".AsMemory(), cancellationToken);
            return 1;
        }

        return _shutdownRequested ? 0 : 1;
    }

    /// <summary>Handles one message body and returns the serialized response, or null for notifications.</summary>
    internal string? Handle(string body)
    {
        JsonRpcRequest? request;
        try
        {
            request = JsonSerializer.Deserialize(body, RedeJson.Compact.JsonRpcRequest);
        }
        catch (JsonException ex)
        {
            return Error(null, JsonRpcErrorCodes.ParseError, $"Parse error: {ex.Message}");
        }

        if (request?.Method is not { } method)
        {
            return Error(request?.Id, JsonRpcErrorCodes.InvalidRequest, "Request has no method.");
        }

        var id = request.Id;
        var isNotification = id is null;

        try
        {
            if (method == ProtocolMethods.Exit)
            {
                _exitRequested = true;
                return null;
            }

            if (!_initialized && method != ProtocolMethods.Initialize)
            {
                return isNotification ? null : Error(id, JsonRpcErrorCodes.ServerNotInitialized, "The server has not been initialized.");
            }

            if (_shutdownRequested)
            {
                return isNotification ? null : Error(id, JsonRpcErrorCodes.InvalidRequest, "The server is shutting down.");
            }

            switch (method)
            {
                case ProtocolMethods.Initialize:
                    return Initialize(id, request.Params);

                case ProtocolMethods.Analyze:
                    var analyzeParams = DeserializeParams(request.Params, RedeJson.Compact.AnalyzeParams);
                    var result = RedeAnalyzer.Analyze(ContractMapper.ToAnalysisInput(analyzeParams));
                    var dto = ContractMapper.ToDto(result, analyzeParams.IncludeIr);
                    return Success(id, JsonSerializer.SerializeToElement(dto, RedeJson.Compact.AnalyzeResultDto));

                case ProtocolMethods.Shutdown:
                    _shutdownRequested = true;
                    return Success(id, JsonNull);

                default:
                    return isNotification ? null : Error(id, JsonRpcErrorCodes.MethodNotFound, $"Unknown method '{method}'.");
            }
        }
        catch (JsonException ex)
        {
            return Error(id, JsonRpcErrorCodes.InvalidParams, $"Invalid params: {ex.Message}");
        }
        catch (Exception ex)
        {
            log.WriteLine($"rede-lang server: internal error handling '{method}': {ex}");
            return Error(id, JsonRpcErrorCodes.InternalError, $"Internal error: {ex.Message}");
        }
    }

    private string Initialize(JsonElement? id, JsonElement? parameters)
    {
        if (_initialized)
        {
            return Error(id, JsonRpcErrorCodes.InvalidRequest, "The server is already initialized.");
        }

        var initializeParams = DeserializeParams(parameters, RedeJson.Compact.InitializeParams);
        var common = initializeParams.ProtocolVersions.Intersect(ContractVersions.SupportedProtocols).ToList();
        if (common.Count == 0)
        {
            return Error(
                id,
                JsonRpcErrorCodes.UnsupportedProtocolVersion,
                $"No common protocol version. Client: [{string.Join(", ", initializeParams.ProtocolVersions)}]; server: [{string.Join(", ", ContractVersions.SupportedProtocols)}].");
        }

        _initialized = true;
        var result = new InitializeResult { ProtocolVersion = common.Max(), Tool = ToolInfo.Create() };
        return Success(id, JsonSerializer.SerializeToElement(result, RedeJson.Compact.InitializeResult));
    }

    private static T DeserializeParams<T>(JsonElement? parameters, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        if (parameters is not { ValueKind: JsonValueKind.Object } element)
        {
            throw new JsonException("Params must be an object.");
        }

        return element.Deserialize(typeInfo) ?? throw new JsonException("Params must be an object.");
    }

    private static string Success(JsonElement? id, JsonElement result) =>
        JsonSerializer.Serialize(new JsonRpcSuccessResponse { Id = id, Result = result }, RedeJson.Compact.JsonRpcSuccessResponse);

    private static string Error(JsonElement? id, int code, string message) =>
        JsonSerializer.Serialize(
            new JsonRpcErrorResponse { Id = id, Error = new JsonRpcError { Code = code, Message = message } },
            RedeJson.Compact.JsonRpcErrorResponse);
}
