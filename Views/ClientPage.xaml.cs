using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class ClientPage : Page
{
    private readonly ManagerContext _context;
    private bool _subscribed;
    private UpdatePreview? _preview;

    public ClientPage()
    {
        InitializeComponent();
        _context = AppServices.RequireContext();
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) => Unsubscribe();
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        _context.StateChanged += OnStateChanged;
        RefreshUi();
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _subscribed = false;
        _context.StateChanged -= OnStateChanged;
    }

    private void OnStateChanged()
    {
        if (DispatcherQueue.HasThreadAccess) RefreshUi();
        else DispatcherQueue.TryEnqueue(RefreshUi);
    }

    private void RefreshUi()
    {
        var state = _context.State;
        var client = state.Client;
        PathText.Text = "客户端路径：" + (string.IsNullOrWhiteSpace(client.Path) ? "-" : client.Path);
        LocalVersionText.Text = "本地提交：" + ShortHash(client.LocalVersion);
        LatestVersionText.Text = "远程最新：" + ShortHash(client.LatestVersion);
        BehindText.Text = string.IsNullOrWhiteSpace(client.LatestVersion)
            ? "落后提交：待检查"
            : client.Behind > 0 ? $"落后提交：{client.Behind} 个" : "落后提交：0";
        PclText.Text = "PCL 配置：" + (client.PclReadOnly ? "只读锁定" : client.PclExists ? "已解锁" : "不存在");
        Progress.Value = state.Progress;
        Progress.Visibility = state.Busy || state.Progress > 0 ? Visibility.Visible : Visibility.Collapsed;
        PhaseText.Text = state.Busy || state.Progress > 0
            ? $"{state.Phase} · {state.Progress}%"
            : "";
        LogText.Text = state.Logs.Count == 0 ? "等待操作..." : string.Join(Environment.NewLine, state.Logs.TakeLast(120));
    }

    private static string ShortHash(string? hash) =>
        string.IsNullOrWhiteSpace(hash) ? "-" : hash[..Math.Min(8, hash.Length)];

    private async void RefreshClicked(object sender, RoutedEventArgs e)
    {
        await _context.RefreshClientAsync();
    }

    private async void CheckClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            _preview = await _context.CheckClientAsync();
            if (_preview.Behind > 0)
            {
                await UiHelpers.ShowUpdatePreviewAsync(
                    XamlRoot,
                    "客户端更新预览",
                    $"发现 {_preview.Behind} 个新提交",
                    _preview.FormatForDisplay());
            }
            else
            {
                await UiHelpers.ShowAsync(XamlRoot, "客户端更新预览", "当前已是最新，没有新提交。");
            }
        }
        catch (Exception ex)
        {
            await UiHelpers.ShowAsync(XamlRoot, "检查失败", ex.Message);
        }
    }

    private async void UpdateClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_preview == null || _preview.Behind == 0)
            {
                _preview = await _context.CheckClientAsync();
            }
            if (_preview.Behind <= 0)
            {
                await UiHelpers.ShowAsync(XamlRoot, "已是最新", "当前没有新的上游提交，不需要更新。");
                return;
            }

            if (!await UiHelpers.ConfirmUpdateAsync(
                    XamlRoot,
                    "确认更新客户端",
                    $"将更新 {_preview.Behind} 个提交，下载变更文件并写入 version.txt；options.txt 会用备份恢复，PCL 配置会重新回锁。",
                    _preview.FormatForDisplay(),
                    "开始更新"))
            {
                return;
            }

            await _context.UpdateClientAsync(_preview);
            _preview = null;
        }
        catch (Exception ex)
        {
            await UiHelpers.ShowAsync(XamlRoot, "更新失败", ex.Message);
        }
    }
}
