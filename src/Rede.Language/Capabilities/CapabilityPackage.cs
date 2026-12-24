using Rede.Language.Text;

namespace Rede.Language.Capabilities;

/// <summary>
/// A capability as the analyzer sees it: an identity and its Rede declaration sources.
/// </summary>
/// <remarks>
/// <para>
/// Capabilities are provided entirely by the host. They exist for a project only once imported (in Reder),
/// and their packaging, distribution, identity scheme and bindings all belong to the host and its package
/// ecosystem. The analyzer receives an already-resolved package and treats <see cref="Id"/> and
/// <see cref="Version"/> as opaque values; it never locates, downloads or interprets packages itself.
/// </para>
/// <para>
/// The declarations are ordinary Rede, parsed by the same parser as application code, so a capability
/// cannot alter the language's grammar. Its operations' conditions ("when") are part of the declarations;
/// only their bodies are external, supplied per target by bindings.
/// </para>
/// </remarks>
public sealed record CapabilityPackage(string Id, string Version, IReadOnlyList<SourceText> Documents)
{
    /// <summary>
    /// Identity values are opaque: they only need to be present. Their format is the host's business.
    /// </summary>
    public static bool IsValidIdentity(string id, string version) =>
        !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(version);
}
