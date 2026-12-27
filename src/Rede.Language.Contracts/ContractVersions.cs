namespace Rede.Language.Contracts;

/// <summary>
/// Versions of each wire format that crosses the process boundary. These are independent of the
/// tool version and the language version. Increment a value only for a breaking change to that format;
/// additive, optional fields do not require a bump.
/// </summary>
public static class ContractVersions
{
    /// <summary>The JSON-RPC server protocol (<c>rede-lang server</c>).</summary>
    public const int Protocol = 1;

    /// <summary>Protocol versions this build can speak, oldest first.</summary>
    public static IReadOnlyList<int> SupportedProtocols { get; } = [Protocol];

    /// <summary>The serialized analyzed-program representation (IR).</summary>
    public const int Ir = 1;

    /// <summary>Capability package metadata (<c>rede.capability.json</c>).</summary>
    public const int CapabilityPackage = 1;

    /// <summary>Project manifest files (<c>rede.project.json</c>).</summary>
    public const int ProjectManifest = 1;

    /// <summary>The release index consumed by Reder to find and install tool versions.</summary>
    public const int ReleaseIndex = 1;
}
