using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using IpodMediaGrabber.Infrastructure;
using IpodMediaGrabber.ViewModels;
using IpodMediaGrabber.Views;

namespace IpodMediaGrabber;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Last-resort guard: an exception on the UI thread is logged instead of killing the app.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            AppLog.Write($"[ERRO] Erro inesperado na interface: {e.Exception.Message}");
            AppLog.WriteFile(e.Exception.ToString());
            e.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel();
            // apply the saved theme variant (Dark is the default)
            RequestedThemeVariant = string.Equals(vm.Config.Theme, "Light", StringComparison.OrdinalIgnoreCase)
                ? Avalonia.Styling.ThemeVariant.Light
                : Avalonia.Styling.ThemeVariant.Dark;
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.ShutdownRequested += (_, _) => vm.OnShutdown();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
