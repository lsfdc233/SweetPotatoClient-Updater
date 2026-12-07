using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class ConfigPage : Page
{
    private readonly ManagerContext _context;
    private bool _subscribed;

    public ConfigPage()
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
        var client = _context.State.Client;
        ConfigPathText.Text = "配置文件：" + (string.IsNullOrWhiteSpace(client.Path)
            ? "-"
            : Path.Combine(client.Path, "PCL", "config.v1.yml"));
        ConfigStateText.Text = "状态：" + (client.PclReadOnly ? "只读锁定" : client.PclExists ? "已解锁" : "未知");
        ConfigExistsText.Text = "PCL 存在：" + (client.PclExists ? "是" : "否");
    }

    private void UnlockClicked(object sender, RoutedEventArgs e) => _context.TogglePcl(false);

    private void LockClicked(object sender, RoutedEventArgs e) => _context.TogglePcl(true);
}
