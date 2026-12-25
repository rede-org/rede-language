using System.Globalization;
using System.Text;

namespace Rede.Language.Cli.Server;

/// <summary>
/// Reads LSP-style framed messages: ASCII headers (only <c>Content-Length</c> is required), a blank line,
/// then exactly Content-Length bytes of UTF-8 JSON.
/// </summary>
public sealed class MessageReader(Stream stream)
{
    private readonly byte[] _single = new byte[1];

    /// <summary>Returns the next message body, or null at a clean end of stream.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        int? contentLength = null;
        var sawHeader = false;
        while (true)
        {
            var line = await ReadHeaderLineAsync(cancellationToken);
            if (line is null)
            {
                if (sawHeader)
                {
                    throw new EndOfStreamException("The stream ended inside a message header.");
                }

                return null;
            }

            sawHeader = true;
            if (line.Length == 0)
            {
                break;
            }

            var colon = line.IndexOf(':');
            if (colon > 0
                && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line[(colon + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var length))
            {
                contentLength = length;
            }
        }

        if (contentLength is not { } bodyLength)
        {
            throw new InvalidDataException("Message is missing a valid Content-Length header.");
        }

        var buffer = new byte[bodyLength];
        await stream.ReadExactlyAsync(buffer, cancellationToken);
        return Encoding.UTF8.GetString(buffer);
    }

    private async Task<string?> ReadHeaderLineAsync(CancellationToken cancellationToken)
    {
        var bytes = new List<byte>();
        while (true)
        {
            var read = await stream.ReadAsync(_single, cancellationToken);
            if (read == 0)
            {
                if (bytes.Count == 0)
                {
                    return null;
                }

                throw new EndOfStreamException("The stream ended inside a message header.");
            }

            if (_single[0] == (byte)'\n')
            {
                if (bytes.Count > 0 && bytes[^1] == (byte)'\r')
                {
                    bytes.RemoveAt(bytes.Count - 1);
                }

                _atStreamStart = false;
                return Encoding.ASCII.GetString([.. bytes]);
            }

            bytes.Add(_single[0]);

            // Some clients' stdin writers (e.g. .NET Framework, as used by Windows PowerShell) emit a UTF-8
            // byte-order mark before the first message. Ignore it at the very start of the stream.
            if (_atStreamStart && bytes is [0xEF, 0xBB, 0xBF])
            {
                bytes.Clear();
            }

            if (bytes.Count >= 3)
            {
                _atStreamStart = false;
            }
        }
    }

    private bool _atStreamStart = true;
}

/// <summary>Writes LSP-style framed messages.</summary>
public sealed class MessageWriter(Stream stream)
{
    public async Task WriteAsync(string json, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }
}
