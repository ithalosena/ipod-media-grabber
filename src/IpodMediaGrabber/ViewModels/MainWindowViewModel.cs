using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpodMediaGrabber.Audible;
using IpodMediaGrabber.Infrastructure;
using IpodMediaGrabber.Jobs;

namespace IpodMediaGrabber.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private const int MaxLogChars = 400_000;
    private readonly StringBuilder _log = new();
    private readonly List<string> _pendingLines = new();
    private bool _flushScheduled;

    public AppConfig Config { get; }
    public JobQueue Queue { get; } = new();
    public MusicTabViewModel Music { get; }
    public AudiobookTabViewModel Audiobook { get; }

    [ObservableProperty] private string _outputFolder;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _logText = "";

    /// <summary>Set by the view: shows a folder picker and returns the chosen path (or null).</summary>
    public Func<string, Task<string?>>? PickFolder { get; set; }

    /// <summary>Set by the view: shows the Audible login dialog for a URL and returns the pasted response URL (or null).</summary>
    public Func<string, Task<string?>>? ShowAudibleLogin { get; set; }

    /// <summary>Artist name + releases → indexes to download (null = canceled). Set by the view.</summary>
    public Func<string, IReadOnlyList<IpodMediaGrabber.Music.ReleaseChoice>, Task<IReadOnlyList<int>?>>? ShowReleasePicker { get; set; }

    public MainWindowViewModel()
    {
        Config = AppConfig.Load();
        _outputFolder = Config.OutputFolder;
        _selectedTab = Math.Clamp(Config.SelectedTab, 0, 1);

        AppLog.LineWritten += OnLogLine;

        // Enable at-rest encryption of Audible tokens before anything can read/write the identity file.
        TokenProtection.Configure();

        Music = new MusicTabViewModel(this);
        Audiobook = new AudiobookTabViewModel(this, new AudibleService());

        AppLog.Write($"iPod Media Grabber iniciado. Dados do app: {AppPaths.DataDir}");
        AppLog.Write($"Pasta de saída: {OutputFolder}");
    }

    partial void OnOutputFolderChanged(string value)
    {
        Config.OutputFolder = value;
        Config.Save();
    }

    partial void OnSelectedTabChanged(int value)
    {
        Config.SelectedTab = value;
        Config.Save();
    }

    /// <summary>Validates and creates the output folder; returns null (and logs) if unusable.</summary>
    public string? EnsureOutputFolder()
    {
        try
        {
            Directory.CreateDirectory(OutputFolder);
            return OutputFolder;
        }
        catch (Exception ex)
        {
            AppLog.Write($"[ERRO] Pasta de saída inválida \"{OutputFolder}\": {ex.Message}. Escolha outra pasta.");
            return null;
        }
    }

    [RelayCommand]
    private async Task ChooseFolder()
    {
        if (PickFolder is null) return;
        var picked = await PickFolder(OutputFolder);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            OutputFolder = picked;
            AppLog.Write($"Pasta de saída: {picked}");
        }
    }

    [RelayCommand]
    private void OpenResultFolder()
    {
        var target = Queue.LastOutputFolder ?? EnsureOutputFolder();
        if (target is not null)
            PlatformHelper.Open(target);
    }

    [RelayCommand]
    private void OpenDataFolder() => PlatformHelper.Open(AppPaths.DataDir);

    [RelayCommand]
    private void ClearFinished() => Queue.ClearFinished();

    [RelayCommand]
    private void CancelAll() => Queue.CancelAll();

    [RelayCommand]
    private void ClearLog()
    {
        lock (_pendingLines) _pendingLines.Clear();
        _log.Clear();
        LogText = "";
    }

    // Log lines arrive from any thread; batch them onto the UI thread.
    private void OnLogLine(string line)
    {
        lock (_pendingLines)
        {
            _pendingLines.Add(line);
            if (_flushScheduled) return;
            _flushScheduled = true;
        }
        DispatcherTimer.RunOnce(FlushLog, TimeSpan.FromMilliseconds(100));
    }

    private void FlushLog()
    {
        string[] lines;
        lock (_pendingLines)
        {
            lines = _pendingLines.ToArray();
            _pendingLines.Clear();
            _flushScheduled = false;
        }
        foreach (var l in lines)
            _log.AppendLine(l);
        if (_log.Length > MaxLogChars)
            _log.Remove(0, _log.Length - MaxLogChars * 3 / 4);
        LogText = _log.ToString();
    }

    public void OnShutdown()
    {
        Queue.CancelAll();
        Config.Save();
    }
}
