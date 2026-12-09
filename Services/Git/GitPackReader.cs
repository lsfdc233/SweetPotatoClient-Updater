using ICSharpCode.SharpZipLib.Zip.Compression;

namespace SweetPotatoManager.Services.Git;

/// <summary>
/// 只实现安装/更新需要的 Git pack v2 读取：
/// commit/tree/blob、ofs-delta、ref-delta，不做 idx、历史遍历或 ref 写入。
/// </summary>
public sealed class GitPackReader
{
    private readonly Stream _pack;
    private readonly GitObjectStore _store;
    private readonly byte[] _input = new byte[64 * 1024];
    private int _inputPos;
    private int _inputLen;
    private long _logicalPos;
    private long _objectCount;

    public GitPackReader(Stream pack, GitObjectStore store)
    {
        _pack = pack;
        _store = store;
    }

    public void Read(IProgress<(long Done, long Total)>? progress = null)
    {
        var signature = new byte[4];
        ReadExactly(signature);
        if (signature[0] != 'P' || signature[1] != 'A' || signature[2] != 'C' || signature[3] != 'K')
        {
            throw new InvalidDataException("不是 Git pack 数据");
        }

        var version = ReadInt32();
        if (version is not (2 or 3))
        {
            throw new InvalidDataException("不支持的 Git pack 版本：" + version);
        }

        var count = ReadInt32();
        if (count < 0) throw new InvalidDataException("非法 pack 对象数");
        progress?.Report((0, count));

        for (var i = 0; i < count; i++)
        {
            var offset = _logicalPos;
            var c = ReadByte();
            var type = (c >> 4) & 0x7;
            long size = c & 0x0f;
            var shift = 4;
            while ((c & 0x80) != 0)
            {
                c = ReadByte();
                size |= (long)(c & 0x7f) << shift;
                shift += 7;
                if (shift > 63) throw new InvalidDataException("pack 对象大小字段过长");
            }
            if (size < 0 || size > int.MaxValue) throw new InvalidDataException("单个 Git 对象过大");

            switch (type)
            {
                case 1:
                case 2:
                case 3:
                case 4:
                {
                    var data = Inflate((int)size);
                    var objectType = (GitObjectType)type;
                    var sha = GitObjectStore.ComputeSha(objectType, data);
                    _store.Add(sha, objectType, data, offset);
                    break;
                }
                case 6:
                {
                    var baseOffset = ReadOfsDeltaBase(offset);
                    var delta = Inflate((int)size);
                    if (!_store.TryGetOffset(baseOffset, out var baseObject))
                    {
                        throw new InvalidDataException("ofs-delta 基对象不在 pack 中");
                    }
                    var data = GitDelta.Apply(baseObject.ReadBytes(), delta);
                    var sha = GitObjectStore.ComputeSha(baseObject.Type, data);
                    _store.Add(sha, baseObject.Type, data, offset);
                    break;
                }
                case 7:
                {
                    var baseSha = ReadSha(20);
                    var delta = Inflate((int)size);
                    if (_store.TryGet(baseSha, out var baseObject))
                    {
                        var data = GitDelta.Apply(baseObject.ReadBytes(), delta);
                        var sha = GitObjectStore.ComputeSha(baseObject.Type, data);
                        _store.Add(sha, baseObject.Type, data, offset);
                    }
                    else
                    {
                        // ref-delta 可以前向引用；等所有对象读完再解析。
                        _store.AddPending(offset, null, baseSha, delta);
                    }
                    break;
                }
                default:
                    throw new InvalidDataException("不支持的 pack 对象类型：" + type);
            }

            _objectCount++;
            progress?.Report((_objectCount, count));
        }

        _store.ResolvePending();

        // 最后 20 字节是 pack 的 SHA-1 校验和；本次不做落盘校验。
        var trailer = new byte[20];
        ReadExactly(trailer);
    }

    private long ReadOfsDeltaBase(long objectOffset)
    {
        var c = ReadByte();
        long value = c & 0x7f;
        while ((c & 0x80) != 0)
        {
            c = ReadByte();
            value = ((value + 1) << 7) + (c & 0x7f);
        }
        var baseOffset = objectOffset - value;
        if (baseOffset < 0) throw new InvalidDataException("ofs-delta 基对象偏移越界");
        return baseOffset;
    }

    private byte[] Inflate(int expectedSize)
    {
        var inflater = new Inflater();
        using var output = new MemoryStream(expectedSize);
        var outBuffer = new byte[64 * 1024];
        long totalProvided = 0;

        while (!inflater.IsFinished)
        {
            if (inflater.IsNeedingDictionary)
            {
                throw new InvalidDataException("Git pack zlib 需要字典，不受支持");
            }
            if (inflater.IsNeedingInput)
            {
                if (_inputPos >= _inputLen)
                {
                    _inputLen = _pack.Read(_input, 0, _input.Length);
                    _inputPos = 0;
                    if (_inputLen <= 0) throw new EndOfStreamException("Git pack 提前结束");
                }
                var provided = _inputLen - _inputPos;
                inflater.SetInput(_input, _inputPos, provided);
                _inputPos = _inputLen;
                totalProvided += provided;
            }

            var written = inflater.Inflate(outBuffer);
            if (written > 0)
            {
                output.Write(outBuffer, 0, written);
                if (output.Length > expectedSize)
                {
                    throw new InvalidDataException("Git pack 解压结果超过声明大小");
                }
            }
            else if (!inflater.IsFinished && !inflater.IsNeedingInput)
            {
                throw new InvalidDataException("Git pack zlib 解压停滞");
            }
        }

        var remaining = inflater.RemainingInput;
        if (remaining < 0 || remaining > _inputLen - _inputPos + totalProvided)
        {
            throw new InvalidDataException("Git pack zlib 输入计数异常");
        }
        _inputPos -= remaining;
        _logicalPos += totalProvided - remaining;

        if (output.Length != expectedSize)
        {
            throw new InvalidDataException($"Git pack 对象大小不匹配：{output.Length} != {expectedSize}");
        }
        return output.ToArray();
    }

    private int ReadByte()
    {
        if (_inputPos >= _inputLen)
        {
            _inputLen = _pack.Read(_input, 0, _input.Length);
            _inputPos = 0;
            if (_inputLen <= 0) throw new EndOfStreamException("Git pack 提前结束");
        }
        _logicalPos++;
        return _input[_inputPos++];
    }

    private void ReadExactly(Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            if (_inputPos >= _inputLen)
            {
                _inputLen = _pack.Read(_input, 0, _input.Length);
                _inputPos = 0;
                if (_inputLen <= 0) throw new EndOfStreamException("Git pack 提前结束");
            }
            var available = _inputLen - _inputPos;
            var take = Math.Min(available, buffer.Length - offset);
            _input.AsSpan(_inputPos, take).CopyTo(buffer[offset..]);
            _inputPos += take;
            offset += take;
            _logicalPos += take;
        }
    }

    private int ReadInt32()
    {
        Span<byte> b = stackalloc byte[4];
        ReadExactly(b);
        return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
    }

    private string ReadSha(int bytes)
    {
        var data = new byte[bytes];
        ReadExactly(data);
        return Convert.ToHexString(data).ToLowerInvariant();
    }
}
