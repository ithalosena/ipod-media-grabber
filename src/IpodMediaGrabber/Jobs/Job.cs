using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpodMediaGrabber.Infrastructure;

namespace IpodMediaGrabber.Jobs;

public enum JobState { Queued, Running, Done, DoneWithWarnings, Failed, Canceled }

/// <summary>
/// Display-facing status shown in the queue row (color + label). Separate from <see cref="JobState"/>,
/// which the queue uses for mechanics: while <see cref="JobState.Running"/>, the phase refines into
/// <see cref="Downloading"/> (cyan) or <see cref="Converting"/> (amber) so the user sees what's happening.
/// </summary>
public enum JobPhase { Queued, Downloading, Converting, Done, DoneWithWarnings, Failed, Canceled }

/// <summary>A unit of work run by <see cref="JobQueue"/> on a background thread. Observable properties are only touched on the UI thread.</summary>
public abstract partial class Job : ObservableObject
{
    protected Job(string kind, string title)
    {
        Kind = kind;
        _title = title;
    }

    public string Kind { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsFinished))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private JobState _state = JobState.Queued;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StateText), nameof(IsRunning))]
    private JobPhase _phase = JobPhase.Queued;               // display only: drives the row color + label
    [ObservableProperty] private double _progress;            // 0..100
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private string _statusText = "Na fila";
    [ObservableProperty] private Avalonia.Media.IImage? _thumbnail; // optional album art shown in the queue row
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasOutput))]
    [NotifyCanExecuteChangedFor(nameof(OpenOutputCommand))]
    private string? _outputFolder;

    public bool IsActive => State is JobState.Queued or JobState.Running;
    public bool IsFinished => !IsActive;
    /// <summary>Actively working (downloading or converting) — drives the subtle shimmer over the row's progress bar.</summary>
    public bool IsRunning => Phase is JobPhase.Downloading or JobPhase.Converting;
    public bool HasOutput => OutputFolder is not null && State is JobState.Done or JobState.DoneWithWarnings;

    public string StateText => Phase switch
    {
        JobPhase.Queued => "Na fila",
        JobPhase.Downloading => "Baixando",
        JobPhase.Converting => "Convertendo",
        JobPhase.Done => "Concluído",
        JobPhase.DoneWithWarnings => "Concluído c/ avisos",
        JobPhase.Failed => "Falhou",
        JobPhase.Canceled => "Cancelado",
        _ => Phase.ToString(),
    };

    internal CancellationTokenSource Cts { get; } = new();

    /// <summary>Do the work. Return <see cref="JobState.Done"/> or <see cref="JobState.DoneWithWarnings"/>; throw to fail.</summary>
    public abstract Task<JobState> RunAsync(JobContext ctx, CancellationToken ct);

    private bool CanCancel() => IsActive;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        Cts.Cancel();
        if (State == JobState.Queued)
        {
            State = JobState.Canceled;
            Phase = JobPhase.Canceled;
            StatusText = "Cancelado antes de iniciar";
        }
        else
            StatusText = "Cancelando…";
    }

    private bool CanOpenOutput() => OutputFolder is not null;

    [RelayCommand(CanExecute = nameof(CanOpenOutput))]
    private void OpenOutput()
    {
        if (OutputFolder is { } f)
            PlatformHelper.Open(Directory.Exists(f) ? f : Path.GetDirectoryName(f) ?? f);
    }

    partial void OnStateChanged(JobState value) => OnPropertyChanged(nameof(HasOutput));
}
