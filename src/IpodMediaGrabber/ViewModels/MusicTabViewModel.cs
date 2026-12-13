using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpodMediaGrabber.Music;

namespace IpodMediaGrabber.ViewModels;

public partial class MusicTabViewModel : ObservableObject
{
    private readonly MainWindowViewModel _main;

    public IReadOnlyList<string> Browsers { get; } = ["chrome", "firefox", "edge"];

    [ObservableProperty] private string _url = "";
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private bool _useCookies;
    [ObservableProperty] private string _cookieBrowser;

    public MusicTabViewModel(MainWindowViewModel main)
    {
        _main = main;
        _useCookies = main.Config.UseBrowserCookies;
        _cookieBrowser = Browsers.Contains(main.Config.CookieBrowser) ? main.Config.CookieBrowser : "firefox";
    }

    partial void OnUseCookiesChanged(bool value)
    {
        _main.Config.UseBrowserCookies = value;
        _main.Config.Save();
    }

    partial void OnCookieBrowserChanged(string value)
    {
        _main.Config.CookieBrowser = value;
        _main.Config.Save();
    }

    partial void OnUrlChanged(string value) => ErrorText = null;

    [RelayCommand]
    private void Enqueue()
    {
        // one or more links (whitespace/newline separated)
        var urls = (Url ?? "").Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (urls.Length == 0)
        {
            ErrorText = "Cole um link do YouTube ou YouTube Music.";
            return;
        }
        foreach (var u in urls)
        {
            if (MusicJob.ValidateUrl(u) is { } err)
            {
                ErrorText = $"{err} ({u})";
                return;
            }
        }

        var folder = _main.EnsureOutputFolder();
        if (folder is null)
        {
            ErrorText = "A pasta de saída não pode ser usada. Escolha outra no topo da janela.";
            return;
        }

        foreach (var u in urls)
            _main.Queue.Enqueue(new MusicJob(u, folder, UseCookies ? CookieBrowser : null, _main.ShowReleasePicker));
        Url = "";
    }

    [RelayCommand]
    private void UpdateYtDlp() => _main.Queue.Enqueue(new UpdateYtDlpJob());
}
