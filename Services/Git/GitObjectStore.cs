using System.Security.Cryptography;

namespace SweetPotatoManager.Services.Git;

public enum GitObjectType
{
    Commit = 1,
    Tree = 2,
    Blob = 3,
    Tag = 4,
}

public sealed class GitObjectRecord
{
    public string Sha { get; init; } = "";
    public GitObjectType Type { get; init; }
    public long Length { get; init; }
    public byte[]? Data { get; init; }
    public string? TempPath { get; init; }

    public byte[] ReadBytes()
    {
        if (Data != null) return Data;
        if (TempPath == null || !File.Exists(TempPath)) throw new IOException("Git 对象数据不存在：" + Sha);
        return File.ReadAllBytes(TempPath);
    }
}

/// <summary>
/// 本次 fetch 的对象临时存储。树/提交保留在内存，blob 落到临时文件，
/// 避免大仓库把整个 pack 放进 RAM。
/// </summary>
public sealed class GitObjectStore : IDisposable
{
    private readonly Dictionary<string, GitObjectRecord> _objects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, GitObjectRecord> _byOffset = new();
    private readonly List<PendingDelta> _pending = new();
    private readonly string _tempDir;
    private readonly Func<string, GitObjectRecord?>? _localResolver;

    public GitObjectStore(string tempDir, Func<string, GitObjectRecord?>? localResolver = null)
    {
        _tempDir = Path.Combine(tempDir, "objects-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _localResolver = localResolver;
    }

    public IReadOnlyDictionary<string, GitObjectRecord> Objects => _objects;
    public string TempDirectory => _tempDir;

    public bool TryGet(string sha, out GitObjectRecord record)
    {
        if (_objects.TryGetValue(sha, out record!)) return true;
        var local = _localResolver?.Invoke(sha);
        if (local != null)
        {
            _objects[sha] = local;
            record = local;
            return true;
        }
        record = null!;
        return false;
    }

    public bool TryGetOffset(long offset, out GitObjectRecord record) =>
        _byOffset.TryGetValue(offset, out record!);

    public void Add(string sha, GitObjectType type, byte[] data, long offset)
    {
        var record = CreateRecord(sha, type, data);
        _objects[sha] = record;
        _byOffset[offset] = record;
    }

    public void AddPending(long offset, GitObjectType? inheritedType, string? baseSha, byte[] delta)
    {
        _pending.Add(new PendingDelta(offset, inheritedType, baseSha, delta));
    }

    public void ResolvePending()
    {
        var remaining = _pending.ToList();
        while (remaining.Count > 0)
        {
            var progress = false;
            for (var i = remaining.Count - 1; i >= 0; i--)
            {
                var pending = remaining[i];
                GitObjectRecord? baseObject = null;
                if (pending.BaseSha != null && TryGet(pending.BaseSha, out var bySha))
                {
                    baseObject = bySha;
                }

                if (baseObject == null) continue;
                var baseBytes = baseObject.ReadBytes();
                var data = GitDelta.Apply(baseBytes, pending.Delta);
                var type = pending.InheritedType ?? baseObject.Type;
                var sha = ComputeSha(type, data);
                var record = CreateRecord(sha, type, data);
                _objects[sha] = record;
                _byOffset[pending.Offset] = record;
                remaining.RemoveAt(i);
                progress = true;
            }
            if (!progress)
            {
                throw new InvalidDataException("pack 中仍有无法解析的 ref-delta 基对象。");
            }
        }
    }

    private GitObjectRecord CreateRecord(string sha, GitObjectType type, byte[] data)
    {
        if (type == GitObjectType.Blob)
        {
            var path = Path.Combine(_tempDir, sha);
            File.WriteAllBytes(path, data);
            return new GitObjectRecord { Sha = sha, Type = type, Length = data.LongLength, TempPath = path };
        }
        return new GitObjectRecord { Sha = sha, Type = type, Length = data.LongLength, Data = data };
    }

    public static string ComputeSha(GitObjectType type, byte[] data)
    {
        var header = System.Text.Encoding.ASCII.GetBytes($"{TypeName(type)} {data.Length}\0");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha.AppendData(header);
        sha.AppendData(data);
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    public static string TypeName(GitObjectType type) => type switch
    {
        GitObjectType.Commit => "commit",
        GitObjectType.Tree => "tree",
        GitObjectType.Blob => "blob",
        GitObjectType.Tag => "tag",
        _ => "blob",
    };

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
        }
        catch
        {
            // 临时文件清理失败不阻断流程
        }
    }

    private sealed record PendingDelta(
        long Offset,
        GitObjectType? InheritedType,
        string? BaseSha,
        byte[] Delta);
}

public static class GitDelta
{
    public static byte[] Apply(byte[] source, byte[] delta)
    {
        var offset = 0;
        var baseSize = ReadSize(delta, ref offset);
        if (baseSize != source.Length)
        {
            throw new InvalidDataException($"delta 基对象大小不匹配：{baseSize} != {source.Length}");
        }
        var resultSize = ReadSize(delta, ref offset);
        var result = new byte[resultSize];
        var outPos = 0;

        while (offset < delta.Length)
        {
            var op = delta[offset++];
            if ((op & 0x80) != 0)
            {
                long copyOffset = 0;
                long copySize = 0;
                if ((op & 0x01) != 0) copyOffset |= delta[offset++];
                if ((op & 0x02) != 0) copyOffset |= (long)delta[offset++] << 8;
                if ((op & 0x04) != 0) copyOffset |= (long)delta[offset++] << 16;
                if ((op & 0x08) != 0) copyOffset |= (long)delta[offset++] << 24;
                if ((op & 0x10) != 0) copySize |= delta[offset++];
                if ((op & 0x20) != 0) copySize |= (long)delta[offset++] << 8;
                if ((op & 0x40) != 0) copySize |= (long)delta[offset++] << 16;
                if (copySize == 0) copySize = 0x10000;

                if (copyOffset < 0 || copyOffset + copySize > source.Length)
                {
                    throw new InvalidDataException("delta copy 越界");
                }
                if (outPos + copySize > result.Length)
                {
                    throw new InvalidDataException("delta 结果越界");
                }
                Array.Copy(source, copyOffset, result, outPos, copySize);
                outPos += (int)copySize;
            }
            else if (op != 0)
            {
                var length = op & 0x7f;
                if (offset + length > delta.Length || outPos + length > result.Length)
                {
                    throw new InvalidDataException("delta insert 越界");
                }
                Array.Copy(delta, offset, result, outPos, length);
                offset += length;
                outPos += length;
            }
            else
            {
                throw new InvalidDataException("delta 包含保留指令 0");
            }
        }

        if (outPos != result.Length)
        {
            throw new InvalidDataException($"delta 结果长度不匹配：{outPos} != {result.Length}");
        }
        return result;
    }

    private static int ReadSize(byte[] data, ref int offset)
    {
        var result = 0;
        var shift = 0;
        while (offset < data.Length)
        {
            var b = data[offset++];
            result |= (b & 0x7f) << shift;
            if ((b & 0x80) == 0) return result;
            shift += 7;
            if (shift > 28) throw new InvalidDataException("delta 大小字段过长");
        }
        throw new InvalidDataException("delta 大小字段截断");
    }
}
