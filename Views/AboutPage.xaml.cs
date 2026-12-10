using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class AboutPage : Page
{
    private readonly ManagerContext _context;

    public AboutPage()
    {
        InitializeComponent();
        _context = AppServices.RequireContext();
        Loaded += (_, _) => RefreshPage();
    }

    private void RefreshPage()
    {
        VersionText.Text = AppInfo.Version;
        BuildInfoText.Text =
            $"版本：{AppInfo.Version}\n.NET：10 · WinUI 3 · Windows App SDK 1.8\n" +
            $"客户端：{(string.IsNullOrWhiteSpace(_context.State.ClientPath) ? "未设置" : _context.State.ClientPath)}\n" +
            $"开发人员模式：{(ConfigStore.Current.DeveloperMode ? "已启用" : "未启用")}";
        if (!string.IsNullOrWhiteSpace(_context.State.Manager.LatestTag))
        {
            UpdateInfoText.Text = $"当前 {AppInfo.Version} · 云端 {_context.State.Manager.LatestTag}";
        }
    }

    private async void CheckUpdateClicked(object sender, RoutedEventArgs e)
    {
        UpdateInfoText.Text = "正在检查主仓库、加速源和备用仓库...";
        await _context.CheckManagerAsync();
        var manager = _context.State.Manager;
        if (!string.IsNullOrWhiteSpace(manager.Error))
        {
            UpdateInfoText.Text = manager.Error;
            await UiHelpers.ShowAsync(XamlRoot, "检查更新失败", manager.Error);
            return;
        }
        UpdateInfoText.Text =
            $"当前 {manager.CurrentVersion}\n云端 {manager.LatestTag}\n资产：{manager.AssetName}";
        if (!manager.UpdateAvailable)
        {
            await UiHelpers.ShowAsync(XamlRoot, "Manager 更新", "当前已是最新版本。");
            return;
        }

        var apply = await UiHelpers.ConfirmAsync(
            XamlRoot,
            "发现 Manager 更新",
            $"当前 {manager.CurrentVersion} → 云端 {manager.LatestTag}\n\n{manager.Body}\n\n" +
            "将先尝试 GitHub 主仓库，再尝试 gh-proxy，最后尝试 Forgejo 备用。下载完成后程序会退出并由助手替换。",
            "下载并更新");
        if (apply)
        {
            await _context.ApplyManagerUpdateAsync();
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 忽略浏览器启动失败
        }
    }

    private void OpenMainRepoClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ManagerMainRepo);
    private void OpenBackupRepoClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ManagerBackupRepo);
    private void OpenProxyClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.GhProxyPrefix + AppInfo.ManagerMainRepo);
    private void OpenContributingClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ManagerMainRepo + "#贡献");
    private void OpenLicenseClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ManagerMainRepo + "/blob/main/LICENSE");
}
