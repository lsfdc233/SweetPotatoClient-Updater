using System.Text;

namespace SweetPotatoManager.Services.Git;

public enum PktLineKind
{
    Data,
    Flush,
    Delimiter,
    ResponseEnd,
}

public sealed class PktLine
{
    public PktLineKind Kind { get; init; }
    public byte[] Data { get; init; } = Array.Empty<byte>();

    public string Text => Encoding.UTF8.GetString(Data);
}

/// <summary>
/// Git packet-line framing.  Length includes the 4-byte header.
/// 0000 flush, 0001 delimiter, 0002 response-end.
/// </summary>
public sealed class PktLineReader
{
    private readonly Stream _stream;

    public PktLineReader(Stream stream)
    {
        _stream = stream;
    }

    public PktLine Read()
    {
        Span<byte> header = stackalloc byte[4];
        ReadExactly(header);
        var text = Encoding.ASCII.GetString(header);
        if (!int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var length) ||
            length < 0)
        {
            throw new InvalidDataException("非法 Git pkt-line 长度：" + text);
        }
        if (length == 0) return new PktLine { Kind = PktLineKind.Flush };
        if (length == 1) return new PktLine { Kind = PktLineKind.Delimiter };
        if (length == 2) return new PktLine { Kind = PktLineKind.ResponseEnd };
        if (length < 4) throw new InvalidDataException("非法 Git pkt-line 长度：" + length);

        var data = new byte[length - 4];
        ReadExactly(data);
        return new PktLine { Kind = PktLineKind.Data, Data = data };
    }

    public void ReadExactly(Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = _stream.Read(buffer[offset..]);
            if (read <= 0) throw new EndOfStreamException("Git 响应提前结束。");
            offset += read;
        }
    }
}

public static class PktLineWriter
{
    public static byte[] Build(Action<PktLineBuilder> build)
    {
        using var stream = new MemoryStream();
        var writer = new PktLineBuilder(stream);
        build(writer);
        return stream.ToArray();
    }
}

public sealed class PktLineBuilder
{
    private readonly Stream _stream;

    public PktLineBuilder(Stream stream)
    {
        _stream = stream;
    }

    public void Data(string text) => Data(Encoding.UTF8.GetBytes(text));

    public void Data(byte[] payload)
    {
        if (payload.Length + 4 > 65520) throw new InvalidOperationException("pkt-line 负载过大");
        var header = Encoding.ASCII.GetBytes((payload.Length + 4).ToString("x4"));
        _stream.Write(header);
        _stream.Write(payload);
    }

    public void Flush() => _stream.Write(Encoding.ASCII.GetBytes("0000"));

    public void Delimiter() => _stream.Write(Encoding.ASCII.GetBytes("0001"));

    public void ResponseEnd() => _stream.Write(Encoding.ASCII.GetBytes("0002"));
}
