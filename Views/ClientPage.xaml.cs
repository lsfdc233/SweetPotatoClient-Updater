using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class ClientPage : Page
{
    private readonly ManagerContext _context;
    private bool _subscribed;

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
        BranchText.Text = "分支：" + client.Branch;
        HeadText.Text = "本地提交：" + client.Head + "  " + client.Subject;
        UpstreamText.Text = "上游：" + client.Upstream;
        SyncText.Text = client.Behind > 0 ? $"同步状态：落后 {client.Behind} 个提交" : "同步状态：已与上游同步";
        Progress.Value = state.Progress;
        Progress.Visibility = state.Busy || state.Progress > 0 ? Visibility.Visible : Visibility.Collapsed;
        PhaseText.Text = state.Busy || state.Progress > 0
            ? $"{state.Phase} · {state.Progress}%"
            : "";
        LogText.Text = state.Logs.Count == 0 ? "等待操作..." : string.Join(Environment.NewLine, state.Logs.TakeLast(120));
    }

    private async void RefreshClicked(object sender, RoutedEventArgs e)
    {
        await _context.RefreshClientAsync();
    }

    private async void CheckClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var preview = await _context.CheckClientAsync();
            await UiHelpers.ShowAsync(XamlRoot, "客户端更新预览",
                preview.Behind > 0
                    ? $"发现 {preview.Behind} 个新提交。\n\n{preview.CommitLog}\n\noptions.txt 将从备份恢复。"
                    : "当前已是最新，没有新提交。");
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
            var preview = _context.LastPreview;
            if (preview == null || preview.Behind == 0)
            {
                preview = await _context.CheckClientAsync();
            }
            if (preview.Behind <= 0)
            {
                await UiHelpers.ShowAsync(XamlRoot, "已是最新", "当前没有新的上游提交，不需要更新。");
                return;
            }

            if (!await UiHelpers.ConfirmAsync(XamlRoot, "确认更新客户端",
                    $"发现 {preview.Behind} 个新提交。\n\n{preview.CommitLog}\n\n" +
                    "更新会丢弃与上游冲突的本地改动；options.txt 会用备份恢复，PCL 配置会重新回锁。\n\n确认开始？",
                    "开始更新"))
            {
                return;
            }
            await _context.UpdateClientAsync(false);
        }
        catch (Exception ex)
        {
            await UiHelpers.ShowAsync(XamlRoot, "更新失败", ex.Message);
        }
    }

    private async void ForceClicked(object sender, RoutedEventArgs e)
    {
        if (!await UiHelpers.ConfirmAsync(XamlRoot, "强制同步",
                "将执行 git reset --hard 并丢弃未提交改动；options.txt 仍会从备份恢复。\n\n确认继续？",
                "强制同步"))
        {
            return;
        }
        await _context.UpdateClientAsync(true);
    }
}
