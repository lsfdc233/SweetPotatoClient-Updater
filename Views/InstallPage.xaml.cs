using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class InstallPage : Page
{
    private readonly ManagerContext _context;
    private UpdatePreview? _preview;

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
            RefreshCurrent();
        };
    }

    private void RefreshCurrent()
    {
        var client = _context.State.Client;
        CurrentClientText.Text = string.IsNullOrWhiteSpace(client.Path)
            ? "当前没有已配置的 SweetPotatoClient。"
            : "目录：" + client.Path;
        CurrentVersionText.Text = string.IsNullOrWhiteSpace(client.LocalVersion)
            ? "版本：未设置"
            : "version.txt：" + client.LocalVersion + "\nPCL：" + (client.PclReadOnly ? "只读锁定" : client.PclExists ? "已解锁" : "不存在");
    }

    private async void CheckUpdateClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            _preview = await _context.CheckClientAsync();
            RefreshCurrent();
            if (_preview.Behind > 0)
            {
                await UiHelpers.ShowUpdatePreviewAsync(XamlRoot, "客户端更新预览",
                    $"发现 {_preview.Behind} 个新提交", _preview.FormatForDisplay());
            }
            else
            {
                await UiHelpers.ShowAsync(XamlRoot, "客户端更新预览", "当前已是最新版本。");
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
            if (_preview == null || _preview.Behind <= 0)
            {
                _preview = await _context.CheckClientAsync();
            }
            if (_preview.Behind <= 0)
            {
                await UiHelpers.ShowAsync(XamlRoot, "已是最新", "没有可应用的更新。");
                return;
            }
            if (!await UiHelpers.ConfirmUpdateAsync(XamlRoot, "确认更新客户端",
                    $"将更新 {_preview.Behind} 个提交，options.txt 会备份恢复，PCL 会重新回锁。",
                    _preview.FormatForDisplay(), "开始更新"))
            {
                return;
            }
            await _context.UpdateClientAsync(_preview);
            _preview = null;
            RefreshCurrent();
            AppServices.Navigate("home");
        }
        catch (Exception ex)
        {
            await UiHelpers.ShowAsync(XamlRoot, "更新失败", ex.Message);
        }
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
                AppServices.Navigate("home");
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
            AppServices.Navigate("home");
        }
        else
        {
            await UiHelpers.ShowAsync(XamlRoot, "不是有效客户端", "该目录缺少 SweetPotatoClient.json 标识文件或 version.txt。");
        }
    }
}
