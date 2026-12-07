using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace SweetPotatoManager;

public static class AppServices
{
    public static ManagerContext? Context { get; set; }
    public static Window? MainWindow { get; set; }

    public static ManagerContext RequireContext() =>
        Context ?? throw new InvalidOperationException("Manager context 尚未初始化");

    public static void Navigate(string tag)
    {
        if (MainWindow is MainWindow window)
        {
            window.Navigate(tag);
        }
    }
}

public static class UiHelpers
{
    public static async Task ShowAsync(XamlRoot? root, string title, string content, string close = "知道了")
    {
        if (root == null) return;
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer
            {
                Content = new TextBlock
                {
                    Text = content,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 620,
                },
                MaxHeight = 440,
            },
            CloseButtonText = close,
            XamlRoot = root,
        };
        await dialog.ShowAsync();
    }

    public static async Task<bool> ConfirmAsync(XamlRoot? root, string title, string content, string yes = "继续")
    {
        if (root == null) return false;
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = content,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 620,
            },
            PrimaryButtonText = yes,
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>
    /// 更新内容使用深色块 + 可滚动区域，避免长提交列表撑破弹窗。
    /// </summary>
    private static (StackPanel Panel, ContentDialog Dialog) BuildUpdateDialog(
        XamlRoot root,
        string title,
        string summary,
        string body,
        bool confirm,
        string yes)
    {
        var panel = new StackPanel
        {
            Spacing = 12,
            MinWidth = 480,
            MaxWidth = 720,
        };

        if (!string.IsNullOrWhiteSpace(summary))
        {
            panel.Children.Add(new TextBlock
            {
                Text = summary,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 71, 85, 105)),
            });
        }

        var contentBlock = new TextBlock
        {
            Text = body,
            TextWrapping = TextWrapping.NoWrap,
            IsTextSelectionEnabled = true,
            FontFamily = new FontFamily("Cascadia Mono"),
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 229, 231, 235)),
            LineHeight = 20,
        };

        var scroll = new ScrollViewer
        {
            Content = contentBlock,
            MaxHeight = 300,
            MinHeight = 110,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(2, 2, 12, 2),
        };

        var darkBlock = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 15, 23, 42)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 51, 65, 85)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            Child = scroll,
        };
        panel.Children.Add(darkBlock);
        panel.Children.Add(new TextBlock
        {
            Text = "滚轮或右侧滚动条查看全部更新内容",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 100, 116, 139)),
        });

        var dialog = new ContentDialog
        {
            Title = title,
            Content = panel,
            CloseButtonText = confirm ? "取消" : "知道了",
            XamlRoot = root,
            MinWidth = 540,
            MaxWidth = 760,
        };
        if (confirm)
        {
            dialog.PrimaryButtonText = yes;
            dialog.DefaultButton = ContentDialogButton.Primary;
        }
        return (panel, dialog);
    }

    public static async Task ShowUpdatePreviewAsync(
        XamlRoot? root,
        string title,
        string summary,
        string body)
    {
        if (root == null) return;
        var (_, dialog) = BuildUpdateDialog(root, title, summary, body, false, "知道了");
        await dialog.ShowAsync();
    }

    public static async Task<bool> ConfirmUpdateAsync(
        XamlRoot? root,
        string title,
        string summary,
        string body,
        string yes = "开始更新")
    {
        if (root == null) return false;
        var (_, dialog) = BuildUpdateDialog(root, title, summary, body, true, yes);
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task<string?> PickFolderAsync()
    {
        var window = AppServices.MainWindow;
        if (window == null) return null;
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        var handle = WindowNative.GetWindowHandle(window);
        InitializeWithWindow.Initialize(picker, handle);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public static BitmapImage? LoadBitmap(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            return new BitmapImage(new Uri(path));
        }
        catch
        {
            return null;
        }
    }

    public static string Shorten(string text, int max)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= max) return text;
        return text[..Math.Max(0, max - 1)] + "…";
    }
}
