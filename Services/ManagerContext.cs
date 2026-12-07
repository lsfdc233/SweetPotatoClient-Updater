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
        _clientService.Log += AddLog;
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
        State.PlayerName = PlayerService.PlayerName;
        var client = AppEnvironment.ResolveClient(explicitClient);
        State.ClientPath = client ?? "";
        if (!string.IsNullOrWhiteSpace(client))
        {
            OptionsBackupService.RestorePending(client);
        }

        await LoadAvatarAsync();
        await RefreshClientAsync();
        AddLog("客户端：" + (string.IsNullOrWhiteSpace(client) ? "未找到" : client));
        AddLog("Git：" + AppEnvironment.GitExecutable(client ?? ""));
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
        State.Phase = "读取客户端状态";
        try
        {
            var snapshot = await Task.Run(() => _clientService.Snapshot(path));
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
            var preview = await Task.Run(() => _clientService.Preview(path));
            LastPreview = preview;
            AddLog($"检查更新：上游有 {preview.Behind} 个提交");
            await RefreshClientAsync();
            return preview;
        }
        finally
        {
            State.Busy = false;
            State.Progress = 0;
            State.Phase = "就绪";
        }
    }

    public async Task<bool> UpdateClientAsync(bool force)
    {
        var path = State.ClientPath;
        if (string.IsNullOrWhiteSpace(path)) return false;
        State.Busy = true;
        State.Progress = 0;
        State.Phase = force ? "强制同步" : "更新客户端";
        var ok = false;
        try
        {
            ok = await Task.Run(() =>
            {
                if (force)
                {
                    return _clientService.ForceSync(path, AddLog, Progress);
                }
                return _clientService.Update(path, AddLog, Progress);
            });
            await RefreshClientAsync();
            return ok;
        }
        finally
        {
            State.Busy = false;
            State.Progress = ok ? 100 : 0;
            State.Phase = ok ? "完成" : "未完成";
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
            else AddLog($"Manager：当前 {snapshot.CurrentVersion}，云端 {snapshot.LatestTag}");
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
        try
        {
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                var percent = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
                Progress(percent, "下载 Manager");
            });
            var ok = await ReleaseService.ApplyFolderUpdateAsync(snapshot, progress);
            AddLog("更新助手已启动，Manager 即将退出。");
            await Task.Delay(700);
            Application.Current.Exit();
            return ok;
        }
        catch (Exception e)
        {
            AddLog("Manager 更新失败：" + e.Message);
            return false;
        }
        finally
        {
            State.Busy = false;
        }
    }

    public async Task<bool> InstallAsync(string target, Action<string>? log = null)
    {
        State.Busy = true;
        State.Phase = "安装客户端";
        try
        {
            var ok = await Task.Run(() => _clientService.Install(target, AddLog));
            if (ok)
            {
                State.ClientPath = target;
                await RefreshClientAsync();
            }
            log?.Invoke(ok ? "安装完成" : "安装失败");
            return ok;
        }
        finally
        {
            State.Busy = false;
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
