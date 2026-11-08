using Avalonia.Threading;
using IpodMediaGrabber.Infrastructure;

namespace IpodMediaGrabber.Jobs;

/// <summary>Thread-safe handle a running job uses to report log lines, progress and status to the UI.</summary>
public sealed class JobContext
{
    private readonly Job _job;
    private double _lastProgress = -1;
    private DateTime _lastProgressPost = DateTime.MinValue;

    public JobContext(Job job) => _job = job;

    public void Log(string message) => AppLog.Write($"[{_job.Kind}] {message}");

    /// <summary>Fraction 0..1, or null for an indeterminate bar.</summary>
    public void Progress(double? fraction)
    {
        if (fraction is double f)
        {
            f = Math.Clamp(f, 0, 1) * 100;
            // throttle UI updates
            if (Math.Abs(f - _lastProgress) < 0.25 && f < 100 && (DateTime.UtcNow - _lastProgressPost).TotalMilliseconds < 500)
                return;
            _lastProgress = f;
            _lastProgressPost = DateTime.UtcNow;
            Dispatcher.UIThread.Post(() => { _job.IsIndeterminate = false; _job.Progress = f; });
        }
        else
        {
            _lastProgress = -1;
            Dispatcher.UIThread.Post(() => _job.IsIndeterminate = true);
        }
    }

    public void Status(string text) => Dispatcher.UIThread.Post(() => _job.StatusText = text);

    /// <summary>Display only: set the queue-row color + label (Downloading = cyan, Converting = amber).</summary>
    public void Phase(JobPhase phase) => Dispatcher.UIThread.Post(() => _job.Phase = phase);

    public void SetTitle(string title) => Dispatcher.UIThread.Post(() => _job.Title = title);

    public void SetOutput(string folder) => Dispatcher.UIThread.Post(() => _job.OutputFolder = folder);

    /// <summary>Show album art in the queue row (display only; does not affect the download/tags).</summary>
    public void SetThumbnail(Avalonia.Media.IImage image) => Dispatcher.UIThread.Post(() => _job.Thumbnail = image);
}
