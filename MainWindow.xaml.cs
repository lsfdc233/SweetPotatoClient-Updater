using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SweetPotatoManager.Services;
using SweetPotatoManager.Views;
using Windows.Graphics;

namespace SweetPotatoManager;

public sealed partial class MainWindow : Window
{
    private readonly ManagerContext _context;
    private bool _initialized;
    private string _currentTag = "";

    public MainWindow()
    {
        InitializeComponent();
        AppServices.MainWindow = this;
        _context = new ManagerContext(DispatcherQueue);
        AppServices.Context = _context;
        _context.StateChanged += UpdateChrome;

        Title = "SweetPotatoClient Manager";
        PaneVersion.Text = AppInfo.Version;
        ResizeAndCenter(1180, 800);
        ApplyBackdrop();

        RootGrid.Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        var explicitClient = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--client=", StringComparison.OrdinalIgnoreCase))
            ?.Substring("--client=".Length);

        await _context.InitializeAsync(explicitClient);
        UpdateChrome();

        if (string.IsNullOrWhiteSpace(_context.State.ClientPath))
        {
            NavView.SelectedItem = null;
            ContentFrame.Navigate(typeof(InstallPage));
            ShowInfo("没有找到 SweetPotatoClient，请先安装或选择已有客户端。", InfoBarSeverity.Warning);
        }
        else
        {
            ForceOverview();
            DispatcherQueue.TryEnqueue(ForceOverview);
        }

        if (string.IsNullOrWhiteSpace(_context.State.PlayerName))
        {
            await PromptPlayerNameAsync();
        }
    }

    private void ForceOverview()
    {
        if (NavView.MenuItems.Count == 0) return;
        var overview = NavView.MenuItems[0] as NavigationViewItem;
        if (overview == null) return;
        NavView.SelectedItem = overview;
        _currentTag = "overview";
        if (ContentFrame.CurrentSourcePageType != typeof(OverviewPage))
        {
            ContentFrame.Navigate(typeof(OverviewPage));
        }
    }

    private void ApplyBackdrop()
    {
        try
        {
            SystemBackdrop = new MicaBackdrop();
        }
        catch
        {
            // Windows 10 / 不支持 Mica 时使用默认背景
        }
    }

    private void ResizeAndCenter(int width, int height)
    {
        try
        {
            AppWindow.Resize(new SizeInt32(width, height));
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            AppWindow.Move(new PointInt32(
                area.WorkArea.X + (area.WorkArea.Width - width) / 2,
                area.WorkArea.Y + (area.WorkArea.Height - height) / 2));
        }
        catch
        {
            // 原型不因窗口 API 失败而退出
        }
    }

    public void Navigate(string tag)
    {
        var item = NavView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;
        NavView.SelectedItem = item;
        NavigateTag(tag);
    }

    private void NavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_initialized) return;
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            NavigateTag(tag);
        }
    }

    private void NavigateTag(string tag)
    {
        if (string.Equals(_currentTag, tag, StringComparison.OrdinalIgnoreCase) &&
            ContentFrame.Content != null)
        {
            return;
        }
        _currentTag = tag;
        var pageType = tag switch
        {
            "client" => typeof(ClientPage),
            "updater" => typeof(UpdaterPage),
            "config" => typeof(ConfigPage),
            "paths" => typeof(PathsPage),
            "logs" => typeof(LogsPage),
            _ => typeof(OverviewPage),
        };
        ContentFrame.Navigate(pageType);
    }

    public void ShowOverview()
    {
        Navigate("overview");
    }

    public void ShowInstall()
    {
        NavView.SelectedItem = null;
        _currentTag = "";
        ContentFrame.Navigate(typeof(InstallPage));
    }

    public void ShowInfo(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        GlobalInfo.Severity = severity;
        GlobalInfo.Message = message;
        GlobalInfo.IsOpen = true;
    }

    private void UpdateChrome()
    {
        PanePlayerName.Text = string.IsNullOrWhiteSpace(_context.State.PlayerName)
            ? "未设置"
            : _context.State.PlayerName;
        PaneVersion.Text = AppInfo.Version;
        if (_context.State.Busy)
        {
            GlobalInfo.Severity = InfoBarSeverity.Informational;
            GlobalInfo.Message = $"{_context.State.Phase} · {_context.State.Progress}%";
            GlobalInfo.IsOpen = true;
        }
        else if (GlobalInfo.Message?.StartsWith("没有找到", StringComparison.Ordinal) == true)
        {
            // 保留安装提示
        }
        else
        {
            GlobalInfo.IsOpen = false;
            GlobalInfo.Message = "";
        }
    }

    private async Task PromptPlayerNameAsync()
    {
        var input = new TextBox
        {
            PlaceholderText = "Minecraft 玩家名，例如 Notch",
            Text = _context.State.PlayerName,
            MaxLength = 32,
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = "未检测到 SweetPotatoClient_PlayerName。玩家名将用于欢迎语、官方皮肤头像和 Git 兜底身份。",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(input);

        var dialog = new ContentDialog
        {
            Title = "设置玩家名",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            if (string.IsNullOrWhiteSpace(input.Text))
            {
                await UiHelpers.ShowAsync(RootGrid.XamlRoot, "玩家名不能为空", "请输入玩家名，或稍后在路径页设置。");
                return;
            }
            await _context.SavePlayerAsync(input.Text.Trim());
        }
    }
}
