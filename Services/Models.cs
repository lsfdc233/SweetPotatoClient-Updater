using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SweetPotatoManager.Services;

public sealed class ClientSnapshot
{
    public string Path { get; init; } = "";
    public bool Exists { get; init; }
    public string LocalVersion { get; init; } = "";
    public string LatestVersion { get; init; } = "";
    public int Behind { get; init; }
    public bool PclExists { get; init; }
    public bool PclReadOnly { get; init; }
    public string Error { get; init; } = "";
    public bool Loading { get; init; }
}

public sealed class ManagerSnapshot
{
    public string CurrentVersion { get; init; } = "";
    public string LatestTag { get; init; } = "";
    public string Body { get; init; } = "";
    public string AssetName { get; init; } = "";
    public string AssetUrl { get; init; } = "";
    public List<string> AssetUrls { get; init; } = new();
    public string Sha256 { get; init; } = "";
    public bool UpdateAvailable { get; init; }
    public string Error { get; init; } = "";
}

public enum FileChangeKind
{
    Added,
    Modified,
    Deleted,
    Renamed,
}

public sealed class FileChangeInfo
{
    public string Path { get; init; } = "";
    public string OldPath { get; init; } = "";
    public FileChangeKind Kind { get; init; }

    public string Display()
    {
        var path = SoftWrap(Path);
        var oldPath = SoftWrap(OldPath);
        return Kind switch
        {
            FileChangeKind.Added => "新增  " + path,
            FileChangeKind.Deleted => "删除  " + path,
            FileChangeKind.Renamed => $"重命名  {oldPath} -> {path}",
            _ => "修改  " + path,
        };
    }

    /// <summary>给长路径插入不可见断点，避免深色更新块内被横向裁切。</summary>
    private static string SoftWrap(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value
            .Replace("/", "/\u200B")
            .Replace("\\", "\\\u200B")
            .Replace("-", "-\u200B")
            .Replace("_", "_\u200B");
    }
}

public sealed class CommitInfo
{
    public string Sha { get; init; } = "";
    public string Title { get; init; } = "";
    public string Message { get; init; } = "";
    public string Author { get; init; } = "";
    public string Created { get; init; } = "";
    public IReadOnlyList<FileChangeInfo> Files { get; init; } = Array.Empty<FileChangeInfo>();
}

public sealed class RepositoryOperation
{
    public string Path { get; init; } = "";
    public string OldPath { get; init; } = "";
    public FileChangeKind Kind { get; init; }
}

public sealed class UpdatePreview
{
    public string ClientPath { get; init; } = "";
    public string LocalVersion { get; init; } = "";
    public string LatestVersion { get; init; } = "";
    public int Behind { get; init; }
    public IReadOnlyList<CommitInfo> Commits { get; init; } = Array.Empty<CommitInfo>();
    public IReadOnlyList<RepositoryOperation> Operations { get; init; } = Array.Empty<RepositoryOperation>();
    public string Error { get; init; } = "";

    public string FormatForDisplay()
    {
        var lines = new List<string>();
        foreach (var commit in Commits)
        {
            AppendWrapped(lines, $"{commit.Sha[..Math.Min(8, commit.Sha.Length)]}  {commit.Title}", "  ");
            var body = commit.Message.Replace("\r\n", "\n").Trim();
            if (!string.IsNullOrWhiteSpace(body))
            {
                foreach (var line in body.Split('\n'))
                {
                    AppendWrapped(lines, line, "  ");
                }
            }
            foreach (var file in commit.Files)
            {
                AppendWrapped(lines, "  " + file.Display(), "    ");
            }
            lines.Add("");
        }
        return string.Join(Environment.NewLine, lines).Trim();
    }

    /// <summary>
    /// 深色块内使用固定字符宽度换行，保证中英文长路径不会横向裁切；
    /// 内容超出高度由 ScrollViewer 垂直滚动。
    /// </summary>
    private static void AppendWrapped(List<string> output, string line, string continuation)
    {
        const int width = 40;
        if (string.IsNullOrEmpty(line))
        {
            output.Add("");
            return;
        }

        var remaining = line;
        while (remaining.Length > width)
        {
            var cut = width;
            for (var i = width; i > width / 2; i--)
            {
                var ch = remaining[i - 1];
                if (ch is ' ' or '/' or '\\' or '-' or '_' or '，' or '。')
                {
                    cut = i;
                    break;
                }
            }
            output.Add(remaining[..cut].TrimEnd());
            remaining = continuation + remaining[cut..].TrimStart();
        }
        output.Add(remaining);
    }
}

public sealed class CommandResult
{
    public int ExitCode { get; init; }
    public string Output { get; init; } = "";
    public bool Ok => ExitCode == 0;
}

public sealed class ManagerState : INotifyPropertyChanged
{
    private string _playerName = "";
    private string _clientPath = "";
    private bool _busy;
    private int _progress;
    private string _phase = "就绪";
    private ClientSnapshot _client = new() { Loading = true };
    private ManagerSnapshot _manager = new() { CurrentVersion = AppInfo.Version };

    public string PlayerName
    {
        get => _playerName;
        set => Set(ref _playerName, value);
    }

    public string ClientPath
    {
        get => _clientPath;
        set => Set(ref _clientPath, value);
    }

    public bool Busy
    {
        get => _busy;
        set => Set(ref _busy, value);
    }

    public int Progress
    {
        get => _progress;
        set => Set(ref _progress, value);
    }

    public string Phase
    {
        get => _phase;
        set => Set(ref _phase, value);
    }

    public ClientSnapshot Client
    {
        get => _client;
        set => Set(ref _client, value);
    }

    public ManagerSnapshot Manager
    {
        get => _manager;
        set => Set(ref _manager, value);
    }

    public ObservableCollection<string> Logs { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public void AddLog(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        foreach (var line in message.Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            Logs.Add(line.TrimEnd());
        }
        while (Logs.Count > 500) Logs.RemoveAt(0);
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public static class AppInfo
{
    public const string Version = "v0.2.5-02500";
    public const string ClientRepositoryApi =
        "https://git.lsfstudio.top:21619/api/v1/repos/LiSFeDCo/SweetPotatoClient";
    public const string ClientRepositoryGit =
        "https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient.git";
    public const string ManagerRepo = "https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient-Updater.git";
    public const string ManagerMainRepo = "https://github.com/lsfdc233/SweetPotatoClient-Manager";
    public const string ManagerBackupRepo = ManagerRepo;
    public const string ManagerMainReleaseApi =
        "https://api.github.com/repos/lsfdc233/SweetPotatoClient-Manager/releases/latest";
    public const string ManagerBackupReleaseApi =
        "https://git.lsfstudio.top:21619/api/v1/repos/LiSFeDCo/SweetPotatoClient-Updater/releases/latest";
    public const string GhProxyPrefix = "https://gh-proxy.com/";
}
