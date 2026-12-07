using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class PathsPage : Page
{
    private readonly ManagerContext _context;
    private bool _subscribed;

    public PathsPage()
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
        ClientPathText.Text = "SweetPotatoClient_PATH：" + (string.IsNullOrWhiteSpace(client.Path) ? "-" : client.Path);
        GitPathText.Text = "SweetPotatoClient_Git_PATH：" +
                           (string.IsNullOrWhiteSpace(client.Path) ? "-" : Path.Combine(client.Path, "git"));
        JavaPathText.Text = "SweetPotatoClient_Java_PATH：" +
                            (string.IsNullOrWhiteSpace(client.Path) ? "-" : Path.Combine(client.Path, "jdk-25.0.5.0.3"));
        PlayerText.Text = "SweetPotatoClient_PlayerName：" +
                          (string.IsNullOrWhiteSpace(_context.State.PlayerName) ? "未设置" : _context.State.PlayerName);
    }

    private async void SelectClicked(object sender, RoutedEventArgs e)
    {
        var folder = await UiHelpers.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (!await _context.SelectAsync(folder))
        {
            await UiHelpers.ShowAsync(XamlRoot, "不是有效客户端", "该目录缺少 SweetPotatoClient 的 .git 或 origin。");
        }
    }

    private void InstallClicked(object sender, RoutedEventArgs e)
    {
        if (AppServices.MainWindow is MainWindow window)
        {
            window.ShowInstall();
        }
    }

    private void OpenClicked(object sender, RoutedEventArgs e) => _context.OpenClientDirectory();
}
