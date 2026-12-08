using System.Text;

namespace SweetPotatoManager.Services;

public sealed class ClientService
{
    private readonly RepositoryService _repository = new();

    public ClientSnapshot Snapshot(string? clientPath)
    {
        if (string.IsNullOrWhiteSpace(clientPath) || !Directory.Exists(clientPath))
        {
            return new ClientSnapshot { Path = clientPath ?? "", Loading = false, Error = "没有客户端" };
        }

        try
        {
            var version = AppEnvironment.ReadVersion(clientPath);
            var pcl = new PclService(clientPath);
            return new ClientSnapshot
            {
                Path = clientPath,
                Exists = Directory.Exists(clientPath),
                LocalVersion = version,
                PclExists = pcl.Exists,
                PclReadOnly = pcl.IsReadOnly,
            };
        }
        catch (Exception e)
        {
            return new ClientSnapshot { Path = clientPath, Exists = false, Error = e.Message };
        }
    }

    public async Task<UpdatePreview> PreviewAsync(string clientPath, CancellationToken ct = default)
    {
        return await _repository.CompareAsync(clientPath, ct);
    }

    public async Task<bool> UpdateAsync(
        string clientPath,
        UpdatePreview preview,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(preview.LatestVersion) || preview.Behind <= 0)
        {
            log("没有需要更新的提交。");
            return false;
        }

        progress(5, "备份 options.txt");
        var optionsBackup = false;
        try
        {
            optionsBackup = OptionsBackupService.Create(clientPath);
            if (optionsBackup) log("已备份 options.txt");
        }
        catch (Exception e)
        {
            log("备份 options.txt 失败：" + e.Message);
            return false;
        }

        var pcl = new PclService(clientPath);
        try
        {
            pcl.Unlock();
            var operations = preview.Operations
                .Where(o => !string.Equals(o.Path, "options.txt", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (operations.Count == 0)
            {
                log("提交没有可应用的文件变更。");
                return false;
            }

            var total = operations.Count;
            var index = 0;
            foreach (var operation in operations)
            {
                ct.ThrowIfCancellationRequested();
                index++;
                progress(10 + (int)(80.0 * index / total), "应用 " + operation.Path);
                switch (operation.Kind)
                {
                    case FileChangeKind.Deleted:
                        DeleteTarget(clientPath, operation.Path);
                        log("删除：" + operation.Path);
                        break;
                    case FileChangeKind.Renamed:
                        if (!string.IsNullOrWhiteSpace(operation.OldPath))
                        {
                            DeleteTarget(clientPath, operation.OldPath);
                            log("删除旧路径：" + operation.OldPath);
                        }
                        await DownloadFileAsync(clientPath, operation.Path, preview.LatestVersion, ct);
                        log("重命名/写入：" + operation.Path);
                        break;
                    default:
                        await DownloadFileAsync(clientPath, operation.Path, preview.LatestVersion, ct);
                        log("写入：" + operation.Path);
                        break;
                }
            }

            AppEnvironment.WriteVersion(clientPath, preview.LatestVersion);
            progress(95, "写入 version.txt");
            log("已更新到 " + preview.LatestVersion);
            return true;
        }
        catch (Exception e)
        {
            log("更新失败：" + e.Message);
            return false;
        }
        finally
        {
            if (optionsBackup)
            {
                if (OptionsBackupService.RestorePending(clientPath)) log("已用备份覆盖 options.txt");
                else log("options.txt 恢复失败，备份保留。");
            }
            pcl.Relock();
            progress(100, "更新完成");
        }
    }

    private async Task DownloadFileAsync(string clientPath, string relative, string hash, CancellationToken ct)
    {
        var target = ResolveSafePath(clientPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target) ?? clientPath);
        await _repository.DownloadRawAsync(relative, hash, target, ct);
    }

    private static void DeleteTarget(string clientPath, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return;
        var target = ResolveSafePath(clientPath, relative);
        if (File.Exists(target)) File.Delete(target);
        var directory = Path.GetDirectoryName(target);
        if (directory != null && Directory.Exists(directory) &&
            !Directory.EnumerateFileSystemEntries(directory).Any() &&
            !string.Equals(directory, clientPath, StringComparison.OrdinalIgnoreCase))
        {
            try { Directory.Delete(directory); } catch { }
        }
    }

    public async Task<bool> InstallAsync(
        string target,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default)
    {
        try
        {
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                log("目标目录不是空目录：" + target);
                return false;
            }
            progress(5, "获取最新提交");
            var hash = await _repository.GetLatestHashAsync("main", ct);
            if (string.IsNullOrWhiteSpace(hash))
            {
                log("无法获取仓库最新提交。");
                return false;
            }
            log("最新提交：" + hash);
            progress(10, "下载客户端归档");
            var downloadProgress = new Progress<(long Done, long Total)>(p =>
            {
                var percent = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
                progress(10 + Math.Min(75, percent * 75 / 100), "下载客户端归档");
            });
            await _repository.InstallArchiveAsync(target, hash, downloadProgress, ct);
            progress(95, "写入 version.txt");
            AppEnvironment.WriteVersion(target, hash);
            AppEnvironment.SaveClientPath(target);
            log("客户端安装完成：" + target);
            return true;
        }
        catch (Exception e)
        {
            log("安装失败：" + e.Message);
            return false;
        }
    }

    /// <summary>
    /// version.txt 缺失/损坏时的恢复：备份 options.txt，下载上游 archive 覆盖客户端，
    /// 写回 version.txt，再恢复 options.txt。
    /// </summary>
    public async Task<bool> RecoverAsync(
        string clientPath,
        Action<string> log,
        Action<int, string> progress,
        CancellationToken ct = default)
    {
        var optionsBackup = false;
        var pcl = new PclService(clientPath);
        try
        {
            optionsBackup = OptionsBackupService.Create(clientPath);
            if (optionsBackup) log("已备份 options.txt");
            pcl.Unlock();
            progress(5, "获取最新提交");
            var hash = await _repository.GetLatestHashAsync("main", ct);
            if (string.IsNullOrWhiteSpace(hash))
            {
                log("无法获取仓库最新提交。");
                return false;
            }
            progress(10, "重新拉取客户端");
            var downloadProgress = new Progress<(long Done, long Total)>(p =>
            {
                var percent = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
                progress(10 + Math.Min(80, percent * 80 / 100), "重新拉取客户端");
            });
            await _repository.InstallArchiveAsync(clientPath, hash, downloadProgress, ct);
            AppEnvironment.WriteVersion(clientPath, hash);
            log("重新拉取完成：" + hash);
            return true;
        }
        catch (Exception e)
        {
            log("重新拉取失败：" + e.Message);
            return false;
        }
        finally
        {
            if (optionsBackup)
            {
                if (OptionsBackupService.RestorePending(clientPath)) log("已用备份覆盖 options.txt");
                else log("options.txt 恢复失败，备份保留。");
            }
            pcl.Relock();
            progress(100, "恢复完成");
        }
    }

    public bool Select(string clientPath, Action<string> log)
    {
        if (!AppEnvironment.IsClientCandidate(clientPath))
        {
            log("该目录不是有效的 SweetPotatoClient 客户端。");
            return false;
        }
        AppEnvironment.SaveClientPath(clientPath);
        log("已选择客户端：" + clientPath);
        return true;
    }

    private static string ResolveSafePath(string clientPath, string relative)
    {
        var normalized = relative.Replace('/', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(clientPath, normalized));
        var root = Path.GetFullPath(clientPath);
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("仓库路径越界：" + relative);
        }
        return full;
    }
}
