using System.Text;

namespace SweetPotatoManager.Services.Git;

public sealed class GitSnapshotResult
{
    public string Commit { get; init; } = "";
    public string Tree { get; init; } = "";
    public int Objects { get; init; }
    public int Files { get; init; }
    public bool Shallow { get; init; }
}

/// <summary>
/// 安装/更新的高层 Git 快照服务。每次操作只在内存/临时目录保留当前 pack，
/// 工作区通过 manifest + tree 缓存判断未变更文件，不创建 .git 对象库。
/// </summary>
public sealed class GitStreamingService
{
    private readonly string _gitUrl;

    public GitStreamingService(string? gitUrl = null)
    {
        _gitUrl = gitUrl ?? AppInfo.ClientRepositoryGit;
    }

    public async Task<string> GetLatestHashAsync(string branch = "main", CancellationToken ct = default)
    {
        var client = new GitSmartHttpClient(_gitUrl);
        await client.DiscoverAsync(ct);
        var reference = await client.GetMainRefAsync(branch, ct);
        return reference.Sha;
    }

    /// <summary>仅供恢复/测试：把指定提交作为完整浅快照写入空目录。</summary>
    public async Task<GitSnapshotResult> InstallCommitAsync(
        string target,
        string want,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default)
    {
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw new IOException("目标目录不是空目录：" + target);
        }
        progress(5, "连接 Git 仓库");
        var client = new GitSmartHttpClient(_gitUrl);
        await client.DiscoverAsync(ct);
        return await FetchAndCheckoutAsync(
            client,
            target,
            want,
            oldManifest: null,
            have: null,
            shallowHave: false,
            deepenOne: true,
            preserveOptions: false,
            log,
            progress,
            ct);
    }

    /// <summary>空目录首版本安装；调用方负责 options/PCL 外层保护。</summary>
    public async Task<GitSnapshotResult> InstallAsync(
        string target,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default)
    {
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw new IOException("目标目录不是空目录：" + target);
        }

        progress(5, "连接 Git 仓库");
        var client = new GitSmartHttpClient(_gitUrl);
        await client.DiscoverAsync(ct);
        var reference = await client.GetMainRefAsync("main", ct);
        log("Git 最新提交：" + reference.Sha);

        return await FetchAndCheckoutAsync(
            client,
            target,
            reference.Sha,
            oldManifest: null,
            have: null,
            shallowHave: false,
            deepenOne: true,
            preserveOptions: false,
            log,
            progress,
            ct);
    }

    /// <summary>
    /// 增量更新；有 manifest 时发送 have，缺失对象时自动回退完整快照。
    /// </summary>
    public async Task<GitSnapshotResult> UpdateAsync(
        string target,
        string? localCommit,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default)
    {
        var manifestStore = new ManifestStore(target);
        var manifest = manifestStore.Load();
        var local = string.IsNullOrWhiteSpace(localCommit)
            ? AppEnvironment.ReadVersion(target)
            : localCommit;

        progress(5, "连接 Git 仓库");
        var client = new GitSmartHttpClient(_gitUrl);
        await client.DiscoverAsync(ct);
        var reference = await client.GetMainRefAsync("main", ct);

        if (manifest == null || string.IsNullOrWhiteSpace(manifest.Commit))
        {
            if (!string.IsNullOrWhiteSpace(local) && local.Length == 40)
            {
                log("没有 .sweetpotato manifest，先 tree-only fetch 建立基线。");
                try
                {
                    if (await TryBootstrapManifestAsync(client, target, local, log, progress, ct))
                    {
                        manifest = manifestStore.Load();
                    }
                }
                catch (Exception e)
                {
                    log("tree-only 基线失败：" + e.Message);
                }
            }

            if (manifest == null)
            {
                log("没有可用的基线，使用完整 Git 快照。");
                return await FetchFullSnapshotOverExistingAsync(client, target, reference.Sha, log, progress, ct);
            }
            local = manifest.Commit;
        }

        if (string.Equals(reference.Sha, local, StringComparison.OrdinalIgnoreCase))
        {
            return new GitSnapshotResult
            {
                Commit = local,
                Tree = manifest.Tree,
                Files = manifest.Files.Count,
                Shallow = manifest.Shallow,
            };
        }

        try
        {
            return await FetchAndCheckoutAsync(
                client,
                target,
                reference.Sha,
                manifest,
                local,
                manifest.Shallow,
                deepenOne: false,
                preserveOptions: true,
                log,
                progress,
                ct);
        }
        catch (Exception e) when (e is MissingGitObjectException or InvalidDataException or IOException)
        {
            log("增量 Git 快照失败，回退完整快照：" + e.Message);
            return await FetchFullSnapshotOverExistingAsync(client, target, reference.Sha, log, progress, ct);
        }
    }

    private async Task<bool> TryBootstrapManifestAsync(
        GitSmartHttpClient client,
        string target,
        string commit,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct)
    {
        var root = Path.Combine(AppEnvironment.TempRoot, "git-baseline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        GitFetchResult? fetch = null;
        try
        {
            progress(10, "tree-only 基线 fetch");
            fetch = await client.FetchAsync(
                commit,
                null,
                false,
                true,
                root,
                new Progress<(long Done, long Total)>(p =>
                {
                    var percent = p.Total > 0 ? 10 + (int)(p.Done * 70 / p.Total) : 10;
                    progress(Math.Min(80, percent), $"基线 tree {p.Done}/{p.Total}");
                }),
                allowThinPack: false,
                localObjects: null,
                filterBlobNone: true,
                ct: ct);

            var commitObject = fetch.Store.Objects.Values.FirstOrDefault(
                o => o.Type == GitObjectType.Commit && o.Sha.Equals(commit, StringComparison.OrdinalIgnoreCase));
            if (commitObject == null) throw new MissingGitObjectException(commit);
            var treeSha = GitCommitParser.ReadTreeSha(commitObject.ReadBytes());
            var manifestStore = new ManifestStore(target);
            manifestStore.WriteCommit(commit, commitObject.ReadBytes());
            var resolver = new GitTreeResolver(fetch.Store, manifestStore.TreesDirectory);
            var files = resolver.Resolve(treeSha);
            manifestStore.Save(new SweetPotatoManifest
            {
                Commit = commit,
                Tree = treeSha,
                Shallow = true,
                Files = files.ToDictionary(
                    pair => pair.Key,
                    pair => new ManifestFile { Blob = pair.Value.BlobSha, Mode = pair.Value.Mode },
                    StringComparer.OrdinalIgnoreCase),
            });
            manifestStore.PruneTrees(resolver.UsedTrees);
            manifestStore.PruneCommits(new[] { commit });
            progress(85, "tree-only 基线完成");
            log($"tree-only 基线：{files.Count} 个文件，tree={treeSha}");
            return true;
        }
        finally
        {
            fetch?.Store.Dispose();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    /// <summary>version.txt 损坏时的完整恢复；调用方负责 options/PCL。</summary>
    public async Task<GitSnapshotResult> RecoverAsync(
        string target,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default)
    {
        var client = new GitSmartHttpClient(_gitUrl);
        await client.DiscoverAsync(ct);
        var reference = await client.GetMainRefAsync("main", ct);
        log("Git 最新提交：" + reference.Sha);
        return await FetchFullSnapshotOverExistingAsync(client, target, reference.Sha, log, progress, ct);
    }

    private async Task<GitSnapshotResult> InstallSnapshotOverExistingAsync(
        string target,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct)
    {
        var client = new GitSmartHttpClient(_gitUrl);
        await client.DiscoverAsync(ct);
        var reference = await client.GetMainRefAsync("main", ct);
        return await FetchFullSnapshotOverExistingAsync(client, target, reference.Sha, log, progress, ct);
    }

    private async Task<GitSnapshotResult> FetchFullSnapshotOverExistingAsync(
        GitSmartHttpClient client,
        string target,
        string want,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct)
    {
        return await FetchAndCheckoutAsync(
            client,
            target,
            want,
            new ManifestStore(target).Load(),
            have: null,
            shallowHave: false,
            deepenOne: true,
            preserveOptions: true,
            log,
            progress,
            ct);
    }

    private async Task<GitSnapshotResult> FetchAndCheckoutAsync(
        GitSmartHttpClient client,
        string target,
        string want,
        SweetPotatoManifest? oldManifest,
        string? have,
        bool shallowHave,
        bool deepenOne,
        bool preserveOptions,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct)
    {
        var root = Path.Combine(AppEnvironment.TempRoot, "git-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        GitFetchResult? fetch = null;
        try
        {
            progress(10, "下载 Git pack");
            var downloadProgress = new Progress<(long Done, long Total)>(p =>
            {
                var percent = p.Total > 0
                    ? 10 + (int)(p.Done * 75 / p.Total)
                    : 10;
                progress(Math.Min(85, percent), $"解析 pack 对象 {p.Done}/{p.Total}");
            });

            var localObjects = CreateLocalObjectResolver(target, oldManifest);
            var allowThinPack = !deepenOne &&
                                !string.IsNullOrWhiteSpace(have) &&
                                localObjects != null;
            if (allowThinPack) log("请求 thin-pack；缺失基对象从 .sweetpotato 本地清单解析。");

            fetch = await client.FetchAsync(
                want,
                have,
                shallowHave,
                deepenOne,
                root,
                downloadProgress,
                allowThinPack,
                localObjects,
                false,
                ct);

            var commitObject = fetch.Store.Objects.Values.FirstOrDefault(
                o => o.Type == GitObjectType.Commit && o.Sha.Equals(want, StringComparison.OrdinalIgnoreCase));
            if (commitObject == null)
            {
                throw new MissingGitObjectException(want);
            }

            var treeSha = GitCommitParser.ReadTreeSha(commitObject.ReadBytes());
            progress(85, "解析 tree");
            var treeResolver = new GitTreeResolver(
                fetch.Store,
                new ManifestStore(target).TreesDirectory);
            var files = treeResolver.Resolve(treeSha);
            log($"Git tree：{files.Count} 个文件，tree={treeSha}");

            progress(90, "写入工作区");
            Checkout(target, files, fetch.Store, oldManifest, preserveOptions);

            var manifest = new SweetPotatoManifest
            {
                Commit = want,
                Tree = treeSha,
                // 客户端只保留当前快照，不保存历史；下一次 fetch 需要把当前
                // 提交声明为 shallow 边界。
                Shallow = true,
                Files = files.ToDictionary(
                    pair => pair.Key,
                    pair => new ManifestFile { Blob = pair.Value.BlobSha, Mode = pair.Value.Mode },
                    StringComparer.OrdinalIgnoreCase),
            };
            var manifestStore = new ManifestStore(target);
            manifestStore.WriteCommit(want, commitObject.ReadBytes());
            manifestStore.Save(manifest);
            manifestStore.PruneTrees(treeResolver.UsedTrees);
            manifestStore.PruneCommits(new[] { want });
            AppEnvironment.WriteVersion(target, want);
            progress(99, "Git 快照完成");
            return new GitSnapshotResult
            {
                Commit = want,
                Tree = treeSha,
                Objects = fetch.Store.Objects.Count,
                Files = files.Count,
                Shallow = true,
            };
        }
        finally
        {
            fetch?.Store.Dispose();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void Checkout(
        string target,
        IReadOnlyDictionary<string, GitTreeEntry> files,
        GitObjectStore store,
        SweetPotatoManifest? oldManifest,
        bool preserveOptions)
    {
        var oldFiles = oldManifest?.Files ?? new Dictionary<string, ManifestFile>(StringComparer.OrdinalIgnoreCase);
        var newPaths = new HashSet<string>(files.Keys, StringComparer.OrdinalIgnoreCase);

        foreach (var (path, entry) in files)
        {
            if (ShouldPreserveOptions(path, preserveOptions)) continue;

            var full = SafePath(target, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full) ?? target);

            if (store.TryGet(entry.BlobSha, out var blob) && blob.Type == GitObjectType.Blob)
            {
                var data = blob.ReadBytes();
                var temp = full + ".sweetpotato-new";
                File.WriteAllBytes(temp, data);
                File.Move(temp, full, true);
                ApplyMode(full, entry.Mode);
                continue;
            }

            if (oldFiles.TryGetValue(path, out var old) &&
                string.Equals(old.Blob, entry.BlobSha, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(full))
            {
                // 未变更的 blob 在增量 pack 中可能被省略，复用本地文件。
                continue;
            }

            throw new MissingGitObjectException(entry.BlobSha);
        }

        foreach (var oldPath in oldFiles.Keys)
        {
            if (newPaths.Contains(oldPath)) continue;
            if (ShouldPreserveOptions(oldPath, preserveOptions)) continue;
            var full = SafePath(target, oldPath);
            if (File.Exists(full)) File.Delete(full);
            DeleteEmptyParents(target, Path.GetDirectoryName(full));
        }
    }

    private static Func<string, GitObjectRecord?>? CreateLocalObjectResolver(
        string target,
        SweetPotatoManifest? manifest)
    {
        if (manifest == null) return null;
        var state = new ManifestStore(target);
        var blobPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, file) in manifest.Files)
        {
            if (!blobPaths.ContainsKey(file.Blob)) blobPaths[file.Blob] = path;
        }

        return sha =>
        {
            if (blobPaths.TryGetValue(sha, out var path))
            {
                try
                {
                    var full = SafePath(target, path);
                    if (!File.Exists(full)) return null;
                    var data = File.ReadAllBytes(full);
                    if (!string.Equals(
                            GitObjectStore.ComputeSha(GitObjectType.Blob, data),
                            sha,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                    return new GitObjectRecord
                    {
                        Sha = sha,
                        Type = GitObjectType.Blob,
                        Length = data.LongLength,
                        Data = data,
                    };
                }
                catch
                {
                    return null;
                }
            }

            var treeFile = Path.Combine(state.TreesDirectory, sha + ".tree");
            if (File.Exists(treeFile))
            {
                try
                {
                    var data = File.ReadAllBytes(treeFile);
                    if (!string.Equals(
                            GitObjectStore.ComputeSha(GitObjectType.Tree, data),
                            sha,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                    return new GitObjectRecord
                    {
                        Sha = sha,
                        Type = GitObjectType.Tree,
                        Length = data.LongLength,
                        Data = data,
                    };
                }
                catch
                {
                    return null;
                }
            }

            var commitFile = Path.Combine(state.CommitsDirectory, sha + ".commit");
            if (File.Exists(commitFile))
            {
                try
                {
                    var data = File.ReadAllBytes(commitFile);
                    if (!string.Equals(
                            GitObjectStore.ComputeSha(GitObjectType.Commit, data),
                            sha,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                    return new GitObjectRecord
                    {
                        Sha = sha,
                        Type = GitObjectType.Commit,
                        Length = data.LongLength,
                        Data = data,
                    };
                }
                catch
                {
                    return null;
                }
            }
            return null;
        };
    }

    private static bool ShouldPreserveOptions(string path, bool preserveOptions) =>
        preserveOptions && string.Equals(path, "options.txt", StringComparison.OrdinalIgnoreCase);

    private static void ApplyMode(string path, string mode)
    {
        if (mode == "100755")
        {
            try
            {
                var attributes = File.GetAttributes(path);
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
            catch
            {
                // Windows 没有 POSIX 执行位
            }
        }
    }

    private static void DeleteEmptyParents(string root, string? directory)
    {
        var fullRoot = Path.GetFullPath(root);
        while (!string.IsNullOrWhiteSpace(directory) &&
               !string.Equals(directory, fullRoot, StringComparison.OrdinalIgnoreCase) &&
               Directory.Exists(directory) &&
               !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            try
            {
                Directory.Delete(directory);
            }
            catch
            {
                break;
            }
            directory = Path.GetDirectoryName(directory);
        }
    }

    private static string SafePath(string root, string relative)
    {
        var normalized = relative.Replace('/', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(root, normalized));
        var fullRoot = Path.GetFullPath(root);
        if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(full, fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Git 路径越界：" + relative);
        }
        return full;
    }
}
