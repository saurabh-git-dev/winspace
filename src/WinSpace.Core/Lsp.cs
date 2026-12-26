using System.Text;

namespace WinSpace.Core;

/// <summary>
/// The message format of the Language Server Protocol, which Harper speaks:
/// "Content-Length: N\r\n\r\n" followed by N bytes of UTF-8 JSON.
/// </summary>
public static class LspFraming
{
    public static byte[] Encode(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        var all = new byte[header.Length + body.Length];
        header.CopyTo(all, 0);
        body.CopyTo(all, header.Length);
        return all;
    }

    /// <summary>Reads one message; null at the end of the stream.</summary>
    public static async Task<string?> ReadAsync(Stream stream, CancellationToken cancel = default)
    {
        var length = -1;
        while (true)
        {
            var line = await ReadHeaderLineAsync(stream, cancel);
            if (line is null) return null;
            if (line.Length == 0)
            {
                if (length >= 0) break;
                continue; // stray blank line before headers
            }
            var colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                length = int.Parse(line[(colon + 1)..].Trim());
        }

        var buffer = new byte[length];
        var read = 0;
        while (read < length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, length - read), cancel);
            if (n == 0) return null;
            read += n;
        }
        return Encoding.UTF8.GetString(buffer);
    }

    private static async Task<string?> ReadHeaderLineAsync(Stream stream, CancellationToken cancel)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            var n = await stream.ReadAsync(one, cancel);
            if (n == 0) return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
            if (one[0] == '\n') break;
            if (one[0] != '\r') bytes.Add(one[0]);
        }
        return Encoding.ASCII.GetString(bytes.ToArray());
    }
}

/// <summary>Converts between LSP positions (line, UTF-16 character) and string offsets.</summary>
public static class TextPositions
{
    public static int OffsetOf(string text, int line, int character)
    {
        var offset = 0;
        for (var l = 0; l < line; l++)
        {
            var next = NextLineStart(text, offset);
            if (next < 0) return text.Length;
            offset = next;
        }
        var lineEnd = LineEnd(text, offset);
        return Math.Min(offset + Math.Max(0, character), lineEnd);
    }

    public static (int Line, int Character) PositionOf(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int line = 0, lineStart = 0;
        while (true)
        {
            var next = NextLineStart(text, lineStart);
            if (next < 0 || next > offset) break;
            line++;
            lineStart = next;
        }
        return (line, offset - lineStart);
    }

    /// <summary>Start of the next line after the one starting at <paramref name="from"/>, or -1.</summary>
    private static int NextLineStart(string text, int from)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (text[i] == '\n') return i + 1;
            if (text[i] == '\r') return i + 1 < text.Length && text[i + 1] == '\n' ? i + 2 : i + 1;
        }
        return -1;
    }

    private static int LineEnd(string text, int from)
    {
        for (var i = from; i < text.Length; i++)
            if (text[i] is '\n' or '\r') return i;
        return text.Length;
    }
}
