using Microsoft.UI.Xaml;
using SweetPotatoManager.Services;

namespace SweetPotatoManager;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        NotificationService.Initialize();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
