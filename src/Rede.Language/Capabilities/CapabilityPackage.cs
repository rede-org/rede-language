using Rede.Language.Ir;
using Rede.Language.Text;

namespace Rede.Language.Capabilities;

/// <summary>
/// A capability as the analyzer sees it: an identity and its Rede declaration sources.
/// </summary>
/// <remarks>
/// <para>
/// Capabilities are provided entirely by the host. They exist for a project only once the host has
/// imported them, and their packaging, distribution, identity scheme and bindings all belong to the host
/// and its package ecosystem. The analyzer receives an already-resolved package and treats <see cref="Id"/>
/// and <see cref="Version"/> as opaque values; it never locates, downloads or interprets packages itself.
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
    /// The language version its declarations are written in (<c>major.minor.patch</c>), whatever version the program uses.
    /// Null means the program's.
    /// </summary>
    public string? LanguageVersion { get; init; }

    /// <summary>
    /// Identity values are opaque: they only need to be present. Their format is the host's business,
    /// except that an id can't begin with <see cref="IrOrigin.ReservedPrefix"/> (<see cref="IsReservedId"/>).
    /// </summary>
    public static bool IsValidIdentity(string id, string version) =>
        !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(version);

    /// <summary>True for an id that could be mistaken for one of Rede's own origins, such as the application's.</summary>
    public static bool IsReservedId(string id) => id.StartsWith(IrOrigin.ReservedPrefix);
}
