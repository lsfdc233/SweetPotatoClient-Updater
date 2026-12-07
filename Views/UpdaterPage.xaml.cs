using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class UpdaterPage : Page
{
    private readonly ManagerContext _context;
    private bool _subscribed;

    public UpdaterPage()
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
        var manager = _context.State.Manager;
        CurrentText.Text = "当前版本：" + manager.CurrentVersion;
        LatestText.Text = "云端版本：" + (string.IsNullOrWhiteSpace(manager.LatestTag) ? "尚未检查" : manager.LatestTag);
        AssetText.Text = "资产：" + (string.IsNullOrWhiteSpace(manager.AssetName) ? "-" : manager.AssetName);
        ShaText.Text = "SHA-256：" + (string.IsNullOrWhiteSpace(manager.Sha256) ? "-" : manager.Sha256);
        BodyText.Text = string.IsNullOrWhiteSpace(manager.Error)
            ? (string.IsNullOrWhiteSpace(manager.Body) ? "-" : manager.Body)
            : manager.Error;
        ApplyButton.IsEnabled = manager.UpdateAvailable &&
                                manager.AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                                !_context.State.Busy;
        ApplyButton.Content = manager.UpdateAvailable ? "下载并更新" : "已是最新";
    }

    private async void CheckClicked(object sender, RoutedEventArgs e)
    {
        await _context.CheckManagerAsync();
    }

    private async void ApplyClicked(object sender, RoutedEventArgs e)
    {
        if (!_context.State.Manager.UpdateAvailable) return;
        if (!await UiHelpers.ConfirmAsync(XamlRoot, "更新 Manager",
                "将下载 WinUI 目录 zip，退出当前进程后由 PowerShell 助手覆盖当前目录并重启。\n\n确认继续？",
                "下载并更新"))
        {
            return;
        }
        await _context.ApplyManagerUpdateAsync();
    }
}
