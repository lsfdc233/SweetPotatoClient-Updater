using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class ToolsPage : Page
{
    private readonly ManagerContext _context;

    public ToolsPage()
    {
        InitializeComponent();
        _context = AppServices.RequireContext();
        Loaded += (_, _) => RefreshPage();
    }

    private void RefreshPage()
    {
        var config = ConfigStore.Current;
        DeveloperBox.IsChecked = config.DeveloperMode;
        DeveloperHint.Text = config.DeveloperMode
            ? "已启用：配置写入 Config/config.yaml，详细日志已开启。"
            : "未启用：普通用户模式。";
        var client = _context.State.Client;
        PclText.Text = string.IsNullOrWhiteSpace(client.Path)
            ? "没有客户端。"
            : $"PCL 配置：{Path.Combine(client.Path, "PCL", "config.v1.yml")}\n状态：" +
              (client.PclReadOnly ? "只读锁定" : client.PclExists ? "已解锁" : "不存在");
        RefreshLog();
    }

    private void RefreshLog()
    {
        try
        {
            LogBox.Text = File.Exists(AppEnvironment.LogPath)
                ? File.ReadAllText(AppEnvironment.LogPath)
                : "暂无日志。";
            if (LogBox.Text.Length > 60000) LogBox.Text = LogBox.Text[^60000..];
        }
        catch (Exception e)
        {
            LogBox.Text = e.Message;
        }
    }

    private void DeveloperChanged(object sender, RoutedEventArgs e)
    {
        var enabled = DeveloperBox.IsChecked == true;
        ConfigStore.Update(c => c.DeveloperMode = enabled);
        DeveloperHint.Text = enabled
            ? "已启用：配置写入 Config/config.yaml，详细日志已开启。"
            : "未启用：普通用户模式。";
    }

    private void UnlockClicked(object sender, RoutedEventArgs e) => _context.TogglePcl(false);
    private void LockClicked(object sender, RoutedEventArgs e) => _context.TogglePcl(true);
    private void RefreshClicked(object sender, RoutedEventArgs e) => RefreshPage();

    private void OpenFolderClicked(object sender, RoutedEventArgs e)
    {
        var path = _context.State.ClientPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
        }
        catch
        {
            // 忽略
        }
    }
}
