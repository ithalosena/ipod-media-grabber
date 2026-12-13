using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using IpodMediaGrabber.Infrastructure;
using IpodMediaGrabber.Music;

namespace IpodMediaGrabber.Views;

public sealed partial class ReleaseRow : ObservableObject
{
    public ReleaseRow(int index, ReleaseChoice choice)
    {
        Index = index;
        Choice = choice;
        _isSelected = choice.SuggestedOn;
    }

    public int Index { get; }
    public ReleaseChoice Choice { get; }
    public string Title => Choice.Title;
    public string Details =>
        $"{Choice.Kind} · {Choice.Tracks} faixa{(Choice.Tracks == 1 ? "" : "s")}" + (Choice.Note is { } n ? $" · {n}" : "");

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private Bitmap? _cover;
}

/// <summary>Lists an artist's releases (with cover, type and track count) and returns the indexes to download.</summary>
public partial class ReleasePickerWindow : Window, INotifyPropertyChanged
{
    public ReleasePickerWindow() : this("", []) { } // designer

    public ReleasePickerWindow(string artist, IReadOnlyList<ReleaseChoice> choices)
    {
        Heading = string.IsNullOrEmpty(artist) ? "Discografia" : $"Discografia: {artist}";
        Rows = choices.Select((c, i) => new ReleaseRow(i, c)).ToList();
        foreach (var r in Rows)
            r.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ReleaseRow.IsSelected)) Refresh(); };
        InitializeComponent();
        DataContext = this;
        _ = LoadCoversAsync();
    }

    public string Heading { get; }
    public List<ReleaseRow> Rows { get; }

    public bool HasSelection => Rows.Any(r => r.IsSelected);

    public string Summary
    {
        get
        {
            var sel = Rows.Where(r => r.IsSelected).ToList();
            return $"{sel.Count} de {Rows.Count} lançamento(s) · {sel.Sum(r => r.Choice.Tracks)} faixa(s)";
        }
    }

    public new event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void Refresh()
    {
        Raise(nameof(Summary));
        Raise(nameof(HasSelection));
    }

    private void Set(Func<ReleaseRow, bool> rule)
    {
        foreach (var r in Rows)
            r.IsSelected = rule(r);
    }

    private void OnAll(object? sender, RoutedEventArgs e) => Set(_ => true);
    private void OnNone(object? sender, RoutedEventArgs e) => Set(_ => false);
    private void OnAlbumsOnly(object? sender, RoutedEventArgs e) => Set(r => r.Choice.Kind != "Single");
    private void OnSuggested(object? sender, RoutedEventArgs e) => Set(r => r.Choice.SuggestedOn);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<int> picked = Rows.Where(r => r.IsSelected).Select(r => r.Index).ToList();
        Close(picked);
    }

    // best-effort: small covers, a few at a time; a failed image just keeps the note icon
    private async Task LoadCoversAsync()
    {
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(Rows.Where(r => r.Choice.CoverUrl is not null).Select(async r =>
        {
            await gate.WaitAsync();
            try
            {
                var bytes = await Http.GetBytesSecureAsync(r.Choice.CoverUrl!, CancellationToken.None);
                using var ms = new MemoryStream(bytes);
                var bmp = Bitmap.DecodeToWidth(ms, 96);
                Dispatcher.UIThread.Post(() => r.Cover = bmp);
            }
            catch { /* keep the icon */ }
            finally { gate.Release(); }
        }));
    }
}
