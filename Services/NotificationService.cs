using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace SweetPotatoManager.Services;

public static class NotificationService
{
    private static bool _ready;

    public static void Initialize()
    {
        try
        {
            AppNotificationManager.Default.Register();
            _ready = true;
            AppEnvironment.Log("Windows 原生通知已注册。");
        }
        catch (Exception e)
        {
            _ready = false;
            AppEnvironment.Log("Windows 原生通知注册失败：" + e.Message);
        }
    }

    public static void Show(string title, string message)
    {
        try
        {
            if (!_ready) Initialize();
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
            AppEnvironment.Log($"通知：{title} - {message}");
        }
        catch (Exception e)
        {
            AppEnvironment.Log("发送 Windows 通知失败：" + e.Message);
        }
    }

    public static void DownloadCompleted(string name, string detail) =>
        Show("下载完成", $"{name}：{detail}");

    public static void UpdateCompleted(string name, string detail) =>
        Show($"{name}更新完成", detail);

    public static void UpdateFailed(string name, string detail) =>
        Show($"{name}更新失败", detail);
}
