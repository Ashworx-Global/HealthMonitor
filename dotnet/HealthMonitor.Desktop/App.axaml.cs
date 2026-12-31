using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

public partial class App : Application
{
    private MainWindow? _window;
    private TrayIcon? _tray;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Palette.Follow(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The window can be closed while the app stays in the tray, so closing it only quits when MainWindow says so.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _window = new MainWindow();
            _window.Closed += (_, _) => desktop.Shutdown();
            ShowTray(_window.Settings.KeepRunning);
            if (_window.Settings.KeepRunning && desktop.Args?.Contains(LoginItem.Argument) == true) _window.StartInBackground();
            else desktop.MainWindow = _window;
            SingleInstance.ShowRequested += () => Dispatcher.UIThread.Post(ShowWindow);
            // Clicking the Dock icon while the window is hidden.
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation) activation.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowWindow(); };
        }

        if (OperatingSystem.IsMacOS()) AddAppMenu();
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The first items of the Mac's app menu, where people look for the version and updates.</summary>
    private void AddAppMenu()
    {
        var about = new NativeMenuItem("About Health Monitor");
        about.Click += (_, _) => { ShowWindow(); _window!.OpenSettings("about"); };
        var check = new NativeMenuItem("Check for Updates…");
        check.Click += async (_, _) => { ShowWindow(); await _window!.ShowUpdatesAsync(); };
        NativeMenu.SetMenu(this, new NativeMenu { Items = { about, check } });
    }

    private void ShowWindow()
    {
        _window!.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Shows or removes the icon in the menu bar or tray.</summary>
    public void ShowTray(bool visible)
    {
        if (_tray is null && visible)
        {
            var open = new NativeMenuItem("Open Health Monitor");
            open.Click += (_, _) => ShowWindow();
            var quit = new NativeMenuItem("Quit");
            quit.Click += (_, _) => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            using var image = AssetLoader.Open(new Uri("avares://HealthMonitor.Desktop/icon.png"));
            _tray = new TrayIcon { ToolTipText = "Health Monitor", Icon = new WindowIcon(image), Menu = new NativeMenu { Items = { open, new NativeMenuItemSeparator(), quit } } };
            _tray.Clicked += (_, _) => ShowWindow();
            TrayIcon.SetIcons(this, [_tray]);
        }
        if (_tray is not null) _tray.IsVisible = visible;
    }
}
