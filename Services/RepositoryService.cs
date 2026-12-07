using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace SweetPotatoManager.Services;

public sealed class RepositoryService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(30),
    };

    public async Task<string> GetLatestHashAsync(string branch = "main", CancellationToken ct = default)
    {
        using var json = await GetJsonAsync($"{AppInfo.ClientRepositoryApi}/git/commits/{Uri.EscapeDataString(branch)}", ct);
        return json.RootElement.TryGetProperty("sha", out var sha) ? sha.GetString() ?? "" : "";
    }

    public async Task<UpdatePreview> CompareAsync(string clientPath, CancellationToken ct = default)
    {
        var local = AppEnvironment.ReadVersion(clientPath);
        if (string.IsNullOrWhiteSpace(local))
        {
            return new UpdatePreview { ClientPath = clientPath, Error = "客户端缺少 version.txt" };
        }

        var latest = await GetLatestHashAsync("main", ct);
        if (string.IsNullOrWhiteSpace(latest))
        {
            return new UpdatePreview { ClientPath = clientPath, LocalVersion = local, Error = "无法获取最新提交" };
        }
        if (string.Equals(local, latest, StringComparison.OrdinalIgnoreCase))
        {
            return new UpdatePreview
            {
                ClientPath = clientPath,
                LocalVersion = local,
                LatestVersion = latest,
                Behind = 0,
            };
        }

        using var json = await GetJsonAsync($"{AppInfo.ClientRepositoryApi}/compare/{local}...{latest}", ct);
        var root = json.RootElement;
        var behind = root.TryGetProperty("total_commits", out var totalNode) ? totalNode.GetInt32() : 0;
        var commits = new List<CommitInfo>();
        if (root.TryGetProperty("commits", out var commitsNode) && commitsNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in commitsNode.EnumerateArray())
            {
                var sha = item.TryGetProperty("sha", out var s) ? s.GetString() ?? "" : "";
                var commit = item.TryGetProperty("commit", out var c) ? c : default;
                var message = commit.ValueKind == JsonValueKind.Object &&
                              commit.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                var author = commit.ValueKind == JsonValueKind.Object &&
                             commit.TryGetProperty("author", out var a) &&
                             a.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                var created = commit.ValueKind == JsonValueKind.Object &&
                              commit.TryGetProperty("author", out var ad) &&
                              ad.TryGetProperty("date", out var dt) ? dt.GetString() ?? "" : "";
                var title = message.Replace("\r\n", "\n").Split('\n').FirstOrDefault()?.Trim() ?? "";
                var files = await GetCommitFilesAsync(sha, ct);
                commits.Add(new CommitInfo
                {
                    Sha = sha,
                    Title = title,
                    Message = message.Trim(),
                    Author = author,
                    Created = created,
                    Files = files,
                });
            }
        }

        var operations = new List<RepositoryOperation>();
        if (root.TryGetProperty("files", out var filesNode) && filesNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var file in filesNode.EnumerateArray())
            {
                var path = file.TryGetProperty("filename", out var fn) ? fn.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(path)) continue;
                var previous = file.TryGetProperty("previous_filename", out var pn) ? pn.GetString() ?? "" : "";
                var status = file.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
                operations.Add(new RepositoryOperation
                {
                    Path = path,
                    OldPath = previous,
                    Kind = ParseKind(status),
                });
            }
        }

        return new UpdatePreview
        {
            ClientPath = clientPath,
            LocalVersion = local,
            LatestVersion = latest,
            Behind = behind > 0 ? behind : commits.Count,
            Commits = commits,
            Operations = operations,
        };
    }

    private static FileChangeKind ParseKind(string status)
    {
        return status.ToLowerInvariant() switch
        {
            "added" => FileChangeKind.Added,
            "removed" or "deleted" => FileChangeKind.Deleted,
            "renamed" => FileChangeKind.Renamed,
            _ => FileChangeKind.Modified,
        };
    }

    private async Task<IReadOnlyList<FileChangeInfo>> GetCommitFilesAsync(string sha, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sha)) return Array.Empty<FileChangeInfo>();
        try
        {
            using var json = await GetJsonAsync($"{AppInfo.ClientRepositoryApi}/git/commits/{sha}", ct);
            if (!json.RootElement.TryGetProperty("files", out var files) ||
                files.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<FileChangeInfo>();
            }
            var result = new List<FileChangeInfo>();
            foreach (var file in files.EnumerateArray())
            {
                var path = file.TryGetProperty("filename", out var fn) ? fn.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(path)) continue;
                var previous = file.TryGetProperty("previous_filename", out var pn) ? pn.GetString() ?? "" : "";
                var status = file.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
                result.Add(new FileChangeInfo
                {
                    Path = path,
                    OldPath = previous,
                    Kind = ParseKind(status),
                });
            }
            return result;
        }
        catch
        {
            return Array.Empty<FileChangeInfo>();
        }
    }

    public async Task DownloadRawAsync(
        string path,
        string hash,
        string target,
        CancellationToken ct = default)
    {
        var encoded = string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
        var url = $"{AppInfo.ClientRepositoryApi}/raw/{encoded}?ref={Uri.EscapeDataString(hash)}";
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new IOException($"下载 {path} 失败：HTTP {(int)response.StatusCode}");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target) ?? AppEnvironment.TempRoot);
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(target);
        await input.CopyToAsync(output, ct);
    }

    public async Task InstallArchiveAsync(
        string target,
        string hash,
        IProgress<(long Done, long Total)>? progress,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(AppEnvironment.TempRoot);
        var zip = Path.Combine(AppEnvironment.TempRoot, $"client-{hash[..12]}.zip");
        if (!File.Exists(zip))
        {
            var url = $"{AppInfo.ClientRepositoryApi}/archive/{hash}.zip";
            await DownloadToFileAsync(url, zip, progress, ct);
        }

        var staging = Path.Combine(AppEnvironment.TempRoot, "extract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            ZipFile.ExtractToDirectory(zip, staging, true);
            var root = ResolveArchiveRoot(staging);
            CopyDirectory(root, target);
            Directory.CreateDirectory(target);
            AppEnvironment.WriteVersion(target, hash);
        }
        finally
        {
            try { Directory.Delete(staging, true); } catch { }
        }
    }

    private static string ResolveArchiveRoot(string staging)
    {
        var entries = Directory.GetFileSystemEntries(staging);
        if (entries.Length != 1 || !Directory.Exists(entries[0])) return staging;
        var only = entries[0];
        if (File.Exists(Path.Combine(only, "version.txt")) ||
            Directory.Exists(Path.Combine(only, "mods")) ||
            Directory.Exists(Path.Combine(only, "config")))
        {
            return only;
        }
        return staging;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? target);
            File.Copy(file, destination, true);
        }
    }

    private static async Task DownloadToFileAsync(
        string url,
        string target,
        IProgress<(long Done, long Total)>? progress,
        CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new IOException($"下载失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        }
        var total = response.Content.Headers.ContentLength ?? -1;
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(target);
        var buffer = new byte[128 * 1024];
        long done = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            progress?.Report((done, total));
        }
    }

    private static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("SweetPotatoClient-Manager-WinUI/0.3");
        using var response = await Http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new IOException($"API {(int)response.StatusCode}：{Shorten(text, 200)}");
        }
        return JsonDocument.Parse(text);
    }

    private static string Shorten(string value, int max) =>
        string.IsNullOrEmpty(value) || value.Length <= max ? value : value[..max] + "…";

    public async Task<byte[]> DownloadRawBytesAsync(string path, string hash, CancellationToken ct = default)
    {
        var encoded = string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
        var url = $"{AppInfo.ClientRepositoryApi}/raw/{encoded}?ref={Uri.EscapeDataString(hash)}";
        return await Http.GetByteArrayAsync(url, ct);
    }
}
