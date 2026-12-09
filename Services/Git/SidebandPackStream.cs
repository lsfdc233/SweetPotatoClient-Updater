using System.Text;

namespace SweetPotatoManager.Services.Git;

/// <summary>
/// fetch 响应的 packfile section 使用 side-band-64k 多路复用：
/// 每个 pkt-line 负载首字节为通道号，只把通道 1 的字节交给 pack 解析器。
/// </summary>
public sealed class SidebandPackStream : Stream
{
    private readonly PktLineReader _reader;
    private byte[] _current = Array.Empty<byte>();
    private int _position;
    private bool _finished;

    public SidebandPackStream(PktLineReader reader)
    {
        _reader = reader;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count <= 0) return 0;
        while (_position >= _current.Length)
        {
            if (_finished) return 0;
            var packet = _reader.Read();
            switch (packet.Kind)
            {
                case PktLineKind.Flush:
                    _finished = true;
                    return 0;
                case PktLineKind.Delimiter:
                case PktLineKind.ResponseEnd:
                    continue;
                case PktLineKind.Data:
                    if (packet.Data.Length == 0) continue;
                    var channel = packet.Data[0];
                    if (channel == 1)
                    {
                        _current = packet.Data[1..];
                        _position = 0;
                        break;
                    }
                    if (channel == 2)
                    {
                        // 服务端进度，忽略。
                        continue;
                    }
                    if (channel == 3)
                    {
                        throw new IOException(
                            "Git 服务端错误：" + Encoding.UTF8.GetString(packet.Data, 1, packet.Data.Length - 1).Trim());
                    }
                    throw new InvalidDataException("未知 Git sideband 通道：" + channel);
            }
        }

        var length = Math.Min(count, _current.Length - _position);
        Buffer.BlockCopy(_current, _position, buffer, offset, length);
        _position += length;
        return length;
    }

    public void Drain()
    {
        try
        {
            Span<byte> buffer = stackalloc byte[4096];
            while (Read(buffer) > 0)
            {
            }
        }
        catch (IOException)
        {
            // 解析失败由上层记录
        }
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
