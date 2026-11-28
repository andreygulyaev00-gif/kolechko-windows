using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Kolechko;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<KolechkoApp>().UseWin32().UseSkia().StartWithClassicDesktopLifetime(args);
}

public sealed class KolechkoApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;
        Name = "Колечко";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
            IRingBackend backend = new WindowsRingBackend();
            var window = new MainWindow();
            var controller = new RingController(window, backend, RingSettings.Load());
            var updateLifetime = new CancellationTokenSource();
            desktop.MainWindow = window;
            window.Opened += async (_, _) =>
            {
                controller.Start();
                var cancellation = updateLifetime.Token;
                var update = await KolechkoUpdates.CheckAsync(cancellation);
                if (update != null && !cancellation.IsCancellationRequested) window.ShowUpdate(update);
            };
            window.Closed += (_, _) =>
            {
                updateLifetime.Cancel();
                updateLifetime.Dispose();
                controller.Dispose();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
