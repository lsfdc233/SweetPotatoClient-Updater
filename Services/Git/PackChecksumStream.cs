using System.Security.Cryptography;

namespace SweetPotatoManager.Services.Git;

/// <summary>
/// 在不缓存整个 pack 的前提下校验 PACK 末尾 20 字节 SHA-1：
/// 保留最后 20 字节作为 trailer，其余字节增量计算 SHA-1。
/// </summary>
public sealed class PackChecksumStream : Stream
{
    private readonly Stream _inner;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
    private readonly Queue<byte> _tail = new();
    private long _total;

    public PackChecksumStream(Stream inner)
    {
        _inner = inner;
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
        var read = _inner.Read(buffer, offset, count);
        for (var i = 0; i < read; i++)
        {
            Accept(buffer[offset + i]);
        }
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        var read = _inner.Read(buffer);
        for (var i = 0; i < read; i++)
        {
            Accept(buffer[i]);
        }
        return read;
    }

    public void Verify()
    {
        if (_total < 20) throw new InvalidDataException("Git pack 太短，缺少校验和");
        var expected = _tail.ToArray();
        var actual = _hash.GetHashAndReset();
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            throw new InvalidDataException(
                $"Git pack SHA-1 校验失败：{Convert.ToHexString(expected).ToLowerInvariant()} != {Convert.ToHexString(actual).ToLowerInvariant()}");
        }
    }

    private void Accept(byte value)
    {
        if (_tail.Count == 20)
        {
            var old = _tail.Dequeue();
            _hash.AppendData(new[] { old });
        }
        _tail.Enqueue(value);
        _total++;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
