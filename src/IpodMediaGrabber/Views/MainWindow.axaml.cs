using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using IpodMediaGrabber.ViewModels;

namespace IpodMediaGrabber.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // keep the log scrolled to the newest line
        LogBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Dispatcher.UIThread.Post(() => LogBox.CaretIndex = LogBox.Text?.Length ?? 0, DispatcherPriority.Background);
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.PickFolder = PickFolderAsync;
            vm.ShowAudibleLogin = url => Dispatcher.UIThread.InvokeAsync(() => new LoginWindow(url).ShowDialog<string?>(this));
            vm.ShowReleasePicker = (artist, choices) => Dispatcher.UIThread.InvokeAsync(
                () => new ReleasePickerWindow(artist, choices).ShowDialog<IReadOnlyList<int>?>(this));
        }
    }

    // View-only: flip the theme variant and remember the choice. Touches no services/jobs.
    private void OnToggleTheme(object? sender, RoutedEventArgs e)
    {
        if (Application.Current is not { } app)
            return;
        var next = app.ActualThemeVariant == ThemeVariant.Light ? ThemeVariant.Dark : ThemeVariant.Light;
        app.RequestedThemeVariant = next;
        if (DataContext is MainWindowViewModel vm)
        {
            vm.Config.Theme = next == ThemeVariant.Light ? "Light" : "Dark";
            vm.Config.Save();
        }
    }

    private async Task<string?> PickFolderAsync(string current)
    {
        IStorageFolder? start = null;
        try
        {
            if (Directory.Exists(current))
                start = await StorageProvider.TryGetFolderFromPathAsync(current);
        }
        catch { /* ignore */ }

        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Escolha a pasta de saída",
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }
}
