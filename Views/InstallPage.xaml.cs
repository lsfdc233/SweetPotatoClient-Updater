using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class InstallPage : Page
{
    private readonly ManagerContext _context;

    public InstallPage()
    {
        InitializeComponent();
        _context = AppServices.RequireContext();
        Loaded += (_, _) =>
        {
            PathBox.Text = _context.State.ClientPath;
            LogText.Text = _context.State.Logs.Count == 0
                ? "等待操作..."
                : string.Join(Environment.NewLine, _context.State.Logs.TakeLast(40));
        };
    }

    private async void BrowseClicked(object sender, RoutedEventArgs e)
    {
        var folder = await UiHelpers.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder)) PathBox.Text = folder;
    }

    private async void InstallClicked(object sender, RoutedEventArgs e)
    {
        var chosen = PathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(chosen))
        {
            await UiHelpers.ShowAsync(XamlRoot, "安装路径为空", "请选择安装位置。");
            return;
        }
        var target = chosen;
        if (!string.Equals(Path.GetFileName(chosen), "SweetPotatoClient", StringComparison.OrdinalIgnoreCase))
        {
            target = Path.Combine(chosen, "SweetPotatoClient");
        }

        InstallButton.IsEnabled = false;
        try
        {
            var ok = await _context.InstallAsync(target);
            if (ok)
            {
                AppServices.Navigate("overview");
            }
            else
            {
                await UiHelpers.ShowAsync(XamlRoot, "安装失败", string.Join(Environment.NewLine, _context.State.Logs.TakeLast(30)));
            }
        }
        finally
        {
            InstallButton.IsEnabled = true;
            LogText.Text = string.Join(Environment.NewLine, _context.State.Logs.TakeLast(40));
        }
    }

    private async void SelectClicked(object sender, RoutedEventArgs e)
    {
        var folder = await UiHelpers.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (await _context.SelectAsync(folder))
        {
            AppServices.Navigate("overview");
        }
        else
        {
            await UiHelpers.ShowAsync(XamlRoot, "不是有效客户端", "该目录缺少 SweetPotatoClient 的 .git 或 origin。");
        }
    }
}
