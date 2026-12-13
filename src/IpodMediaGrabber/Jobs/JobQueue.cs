using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Channels;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using IpodMediaGrabber.Infrastructure;

namespace IpodMediaGrabber.Jobs;

/// <summary>
/// Sequential job queue. Jobs run one at a time on a background worker (never the UI thread);
/// every failure is caught and reported on the job, so a bad job can't crash the app or stall the queue.
/// </summary>
public sealed partial class JobQueue : ObservableObject
{
    private readonly Channel<Job> _channel = Channel.CreateUnbounded<Job>(new UnboundedChannelOptions { SingleReader = true });

    public ObservableCollection<Job> Jobs { get; } = new();

    [ObservableProperty] private double _overallProgress;
    [ObservableProperty] private string _overallText = "Fila vazia";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _lastOutputFolder;

    public JobQueue()
    {
        _ = Task.Run(WorkerAsync);
    }

    /// <summary>Call on the UI thread.</summary>
    public void Enqueue(Job job)
    {
        job.PropertyChanged += OnJobChanged;
        Jobs.Add(job);
        _channel.Writer.TryWrite(job);
        AppLog.Write($"[{job.Kind}] Na fila: {job.Title}");
        Recompute();
    }

    public void ClearFinished()
    {
        foreach (var j in Jobs.Where(j => j.IsFinished).ToList())
        {
            j.PropertyChanged -= OnJobChanged;
            Jobs.Remove(j);
        }
        Recompute();
    }

    public void CancelAll()
    {
        foreach (var j in Jobs.Where(j => j.IsActive).ToList())
            j.CancelCommand.Execute(null);
    }

    private async Task WorkerAsync()
    {
        await foreach (var job in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (job.Cts.IsCancellationRequested)
                continue; // canceled while queued (state already set on UI thread)

            await OnUi(() => { job.State = JobState.Running; job.Phase = JobPhase.Downloading; job.StatusText = "Iniciando…"; });
            var ctx = new JobContext(job);
            ctx.Log($"Iniciando: {job.Title}");

            JobState final;
            string status;
            try
            {
                final = await job.RunAsync(ctx, job.Cts.Token).ConfigureAwait(false);
                status = final switch
                {
                    JobState.DoneWithWarnings => "Concluído com avisos (veja o log)",
                    JobState.Canceled => "Cancelado",
                    _ => "Concluído",
                };
                ctx.Log($"{status}: {job.Title}");
            }
            catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
            {
                final = JobState.Canceled;
                status = "Cancelado";
                ctx.Log($"Cancelado: {job.Title}");
            }
            catch (UserFacingException ex)
            {
                final = JobState.Failed;
                status = ex.Message;
                ctx.Log($"[ERRO] {ex.Message}");
                if (ex.InnerException is not null)
                    AppLog.WriteFile(ex.InnerException.ToString());
            }
            catch (Exception ex)
            {
                final = JobState.Failed;
                status = $"Erro inesperado: {ex.Message}";
                ctx.Log($"[ERRO] Erro inesperado ({ex.GetType().Name}): {ex.Message}");
                AppLog.WriteFile(ex.ToString());
            }

            await OnUi(() =>
            {
                job.State = final;
                job.Phase = final switch
                {
                    JobState.Done => JobPhase.Done,
                    JobState.DoneWithWarnings => JobPhase.DoneWithWarnings,
                    JobState.Canceled => JobPhase.Canceled,
                    _ => JobPhase.Failed,
                };
                job.StatusText = status;
                job.IsIndeterminate = false;
                if (final is JobState.Done or JobState.DoneWithWarnings)
                {
                    job.Progress = 100;
                    if (job.OutputFolder is not null)
                        LastOutputFolder = job.OutputFolder;
                }
            });
        }
    }

    private void OnJobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Job.Progress) or nameof(Job.State) or nameof(Job.StatusText))
            Recompute();
    }

    private void Recompute()
    {
        var total = Jobs.Count;
        var running = Jobs.FirstOrDefault(j => j.State == JobState.Running);
        var finished = Jobs.Count(j => j.IsFinished);
        IsBusy = Jobs.Any(j => j.IsActive);

        if (total == 0)
        {
            OverallProgress = 0;
            OverallText = "Fila vazia";
            return;
        }

        OverallProgress = (finished + (running?.Progress ?? 0) / 100.0) / total * 100.0;
        OverallText = running is not null
            ? $"{finished + 1} de {total}: {running.Title} — {running.StatusText}"
            : IsBusy ? $"{finished} de {total} concluídos" : $"Pronto — {total} job(s) processado(s)";
    }

    private static Task OnUi(Action a) => Dispatcher.UIThread.InvokeAsync(a).GetTask();
}
