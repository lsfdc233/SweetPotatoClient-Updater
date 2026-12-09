using System.Text;
using SweetPotatoManager.Services.Git;

namespace SweetPotatoManager.Services;

public sealed class ClientService
{
    private readonly RepositoryService _repository = new();
    private readonly GitStreamingService _git = new();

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
        if (preview.Behind <= 0)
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
            progress(10, "建立 Git 增量连接");
            log("开始 Git 增量 fetch" + (string.IsNullOrWhiteSpace(preview.LocalVersion) ? "" : "，have=" + preview.LocalVersion));
            var result = await _git.UpdateAsync(
                clientPath,
                preview.LocalVersion,
                log,
                (value, phase) => progress(10 + Math.Min(85, value * 85 / 100), phase),
                ct);
            log($"Git 快照完成：{result.Commit}，{result.Files} 个文件，shallow={result.Shallow}");
            progress(98, "写入完成");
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
            progress(5, "连接 Git 仓库");
            var result = await _git.InstallAsync(
                target,
                log,
                (value, phase) => progress(5 + Math.Min(90, value * 90 / 100), phase),
                ct);
            progress(96, "保存客户端路径");
            AppEnvironment.SaveClientPath(target);
            log($"客户端安装完成：{target} @ {result.Commit}，{result.Files} 个文件");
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
            progress(5, "连接 Git 仓库");
            var result = await _git.RecoverAsync(
                clientPath,
                log,
                (value, phase) => progress(5 + Math.Min(90, value * 90 / 100), phase),
                ct);
            log($"Git 快照恢复完成：{result.Commit}，{result.Files} 个文件");
            progress(98, "恢复完成");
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
