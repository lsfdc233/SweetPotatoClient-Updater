using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace SweetPotatoManager.Services;

public sealed class ManagerContext
{
    private readonly DispatcherQueue _dispatcher;
    private readonly ClientService _clientService = new();

    public ManagerState State { get; } = new();
    public string? AvatarPath { get; private set; }
    public UpdatePreview? LastPreview { get; private set; }

    public ManagerContext(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        State.PropertyChanged += (_, _) => StateChanged?.Invoke();
    }

    public event Action? StateChanged;

    public void AddLog(string message)
    {
        AppEnvironment.Log(message);
        if (_dispatcher.HasThreadAccess)
        {
            State.AddLog(message);
        }
        else
        {
            _dispatcher.TryEnqueue(() => State.AddLog(message));
        }
    }

    public async Task InitializeAsync(string? explicitClient)
    {
        var config = await Task.Run(() => ConfigStore.Current);
        State.PlayerName = config.PlayerName;
        var configClient = config.ClientPath;
        var client = AppEnvironment.ResolveClient(explicitClient ?? configClient);
        if (!string.IsNullOrWhiteSpace(client))
        {
            await Task.Run(() => LegacyMigrator.MigrateClient(client));
            AppEnvironment.SaveClientPath(client);
        }
        State.ClientPath = client ?? "";

        await LoadAvatarAsync();
        await RefreshClientAsync();
        AddLog("配置文件：" + ConfigStore.ConfigFile);
        AddLog("客户端：" + (string.IsNullOrWhiteSpace(client) ? "未找到" : client));
        if (!string.IsNullOrWhiteSpace(client))
        {
            AddLog("version.txt：" + AppEnvironment.ReadVersion(client));
        }
    }

    public async Task LoadAvatarAsync()
    {
        var path = await PlayerService.LoadAvatarAsync(State.PlayerName);
        AvatarPath = path ?? PlayerService.FallbackAvatar();
        StateChanged?.Invoke();
    }

    public async Task RefreshClientAsync()
    {
        var path = State.ClientPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            State.Client = new ClientSnapshot { Path = "", Loading = false, Error = "没有客户端" };
            return;
        }
        State.Busy = true;
        State.Phase = "读取客户端";
        try
        {
            var previous = State.Client;
            var snapshot = await Task.Run(() => _clientService.Snapshot(path));
            if (string.Equals(previous.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                snapshot = new ClientSnapshot
                {
                    Path = snapshot.Path,
                    Exists = snapshot.Exists,
                    LocalVersion = snapshot.LocalVersion,
                    LatestVersion = previous.LatestVersion,
                    Behind = previous.Behind,
                    PclExists = snapshot.PclExists,
                    PclReadOnly = snapshot.PclReadOnly,
                    Error = snapshot.Error,
                };
            }
            State.Client = snapshot;
            if (!string.IsNullOrWhiteSpace(snapshot.Error)) AddLog(snapshot.Error);
        }
        finally
        {
            State.Busy = false;
            State.Phase = "就绪";
        }
    }

    public async Task<UpdatePreview> CheckClientAsync()
    {
        var path = State.ClientPath;
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("没有客户端");
        State.Busy = true;
        State.Phase = "检查客户端更新";
        State.Progress = 5;
        try
        {
            var preview = await _clientService.PreviewAsync(path);
            LastPreview = preview;
            State.Client = new ClientSnapshot
            {
                Path = path,
                Exists = true,
                LocalVersion = preview.LocalVersion,
                LatestVersion = preview.LatestVersion,
                Behind = preview.Behind,
                PclExists = State.Client.PclExists,
                PclReadOnly = State.Client.PclReadOnly,
                Error = preview.Error,
            };
            AddLog($"检查更新：本地 {preview.LocalVersion[..Math.Min(8, preview.LocalVersion.Length)]}，最新 {preview.LatestVersion[..Math.Min(8, preview.LatestVersion.Length)]}，落后 {preview.Behind} 个提交");
            return preview;
        }
        finally
        {
            State.Busy = false;
            State.Progress = 0;
            State.Phase = "就绪";
        }
    }

    public async Task<bool> UpdateClientAsync(UpdatePreview preview)
    {
        var path = State.ClientPath;
        if (string.IsNullOrWhiteSpace(path)) return false;
        State.Busy = true;
        State.Progress = 0;
        State.Phase = "更新客户端";
        NotificationService.Show("开始更新客户端", $"准备更新 {preview.Behind} 个提交");
        var ok = false;
        try
        {
            ok = await _clientService.UpdateAsync(path, preview, AddLog, Progress);
            await RefreshClientAsync();
            if (ok) NotificationService.UpdateCompleted("客户端", $"已更新到 {preview.LatestVersion[..Math.Min(8, preview.LatestVersion.Length)]}");
            else NotificationService.UpdateFailed("客户端", "更新未完成，请查看运行日志。");
            return ok;
        }
        finally
        {
            State.Busy = false;
            State.Progress = ok ? 100 : 0;
            State.Phase = ok ? "更新完成" : "更新失败";
        }
    }

    public void Progress(int value, string phase)
    {
        if (_dispatcher.HasThreadAccess)
        {
            State.Progress = value;
            State.Phase = phase;
        }
        else
        {
            _dispatcher.TryEnqueue(() =>
            {
                State.Progress = value;
                State.Phase = phase;
            });
        }
    }

    public async Task CheckManagerAsync()
    {
        State.Busy = true;
        State.Phase = "检查 Manager 更新";
        try
        {
            var snapshot = await ReleaseService.FetchLatestAsync();
            State.Manager = snapshot;
            if (!string.IsNullOrWhiteSpace(snapshot.Error)) AddLog(snapshot.Error);
            else
            {
                AddLog($"Manager：当前 {snapshot.CurrentVersion}，云端 {snapshot.LatestTag}");
                if (snapshot.UpdateAvailable)
                {
                    NotificationService.Show("发现 Manager 更新", $"{snapshot.CurrentVersion} → {snapshot.LatestTag}");
                }
            }
        }
        finally
        {
            State.Busy = false;
            State.Phase = "就绪";
        }
    }

    public async Task<bool> ApplyManagerUpdateAsync()
    {
        var snapshot = State.Manager;
        if (!snapshot.UpdateAvailable) return false;
        if (!snapshot.AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            AddLog("当前 Release 没有 WinUI 目录 zip，无法自动更新。");
            return false;
        }
        State.Busy = true;
        State.Phase = "下载 Manager";
        NotificationService.Show("开始下载 Manager", snapshot.LatestTag);
        try
        {
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                var percent = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
                Progress(percent, "下载 Manager");
            });
            var ok = await ReleaseService.ApplyFolderUpdateAsync(snapshot, progress);
            AddLog("更新助手已启动，Manager 即将退出。");
            NotificationService.DownloadCompleted("Manager", snapshot.LatestTag);
            await Task.Delay(700);
            Application.Current.Exit();
            return ok;
        }
        catch (Exception e)
        {
            AddLog("Manager 更新失败：" + e.Message);
            NotificationService.UpdateFailed("Manager", e.Message);
            return false;
        }
        finally
        {
            State.Busy = false;
        }
    }

    public async Task<bool> InstallAsync(string target)
    {
        State.Busy = true;
        State.Phase = "安装客户端";
        State.Progress = 0;
        NotificationService.Show("开始安装客户端", target);
        var ok = false;
        try
        {
            ok = await _clientService.InstallAsync(target, AddLog, Progress);
            if (ok)
            {
                State.ClientPath = target;
                await RefreshClientAsync();
                NotificationService.UpdateCompleted("首版本客户端", "安装完成");
            }
            else
            {
                NotificationService.UpdateFailed("首版本客户端", "安装失败，请查看运行日志。");
            }
            return ok;
        }
        finally
        {
            State.Busy = false;
            State.Progress = ok ? 100 : 0;
            State.Phase = "就绪";
        }
    }

    public async Task<bool> SelectAsync(string target)
    {
        var ok = await Task.Run(() => _clientService.Select(target, AddLog));
        if (ok)
        {
            State.ClientPath = target;
            await RefreshClientAsync();
        }
        return ok;
    }

    public async Task<bool> RecoverClientAsync()
    {
        var path = State.ClientPath;
        if (string.IsNullOrWhiteSpace(path)) return false;
        State.Busy = true;
        State.Phase = "重新拉取客户端";
        State.Progress = 0;
        var ok = false;
        try
        {
            NotificationService.Show("开始重新拉取客户端", "version.txt 无效，正在从上游恢复");
            ok = await _clientService.RecoverAsync(path, AddLog, Progress);
            await RefreshClientAsync();
            if (ok) NotificationService.UpdateCompleted("客户端恢复", "已重新拉取并写入 version.txt");
            else NotificationService.UpdateFailed("客户端恢复", "重新拉取失败，请查看运行日志。");
            return ok;
        }
        finally
        {
            State.Busy = false;
            State.Progress = ok ? 100 : 0;
            State.Phase = ok ? "恢复完成" : "恢复失败";
        }
    }

    public async Task<bool> SavePlayerAsync(string name)
    {
        try
        {
            PlayerService.SavePlayerName(name);
            State.PlayerName = name.Trim();
            await LoadAvatarAsync();
            AddLog("玩家名已保存：" + State.PlayerName);
            return true;
        }
        catch (Exception e)
        {
            AddLog("保存玩家名失败：" + e.Message);
            return false;
        }
    }

    public void TogglePcl(bool lockConfig)
    {
        if (string.IsNullOrWhiteSpace(State.ClientPath)) return;
        try
        {
            var pcl = new PclService(State.ClientPath);
            if (lockConfig) pcl.Relock(); else pcl.Unlock();
            _ = RefreshClientAsync();
            AddLog(lockConfig ? "PCL 配置已回锁。" : "PCL 配置已解锁。");
        }
        catch (Exception e)
        {
            AddLog("修改 PCL 配置失败：" + e.Message);
        }
    }

    public void OpenClientDirectory()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(State.ClientPath) && Directory.Exists(State.ClientPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", State.ClientPath) { UseShellExecute = true });
            }
        }
        catch
        {
            // 忽略
        }
    }
}
