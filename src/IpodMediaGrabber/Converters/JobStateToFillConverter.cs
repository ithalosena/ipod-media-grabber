using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using IpodMediaGrabber.Jobs;

namespace IpodMediaGrabber.Converters;

/// <summary>
/// View-only: maps a job's <see cref="JobPhase"/> to the progress-bar fill brush.
/// Downloading = bright cyan, converting = amber/gold, done = aqua-green/lime,
/// queued = muted blue-gray, failed = red, canceled = gray.
/// </summary>
public sealed class JobStateToFillConverter : IValueConverter
{
    public static readonly JobStateToFillConverter Instance = new();

    private static IBrush Vertical(string top, string mid, string bottom) => new LinearGradientBrush
    {
        StartPoint = new(new(0, 0), Avalonia.RelativeUnit.Relative),
        EndPoint = new(new(0, 1), Avalonia.RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse(top), 0),
            new GradientStop(Color.Parse(mid), 0.5),
            new GradientStop(Color.Parse(bottom), 1),
        },
    };

    // Built once; brushes are immutable here so sharing is safe.
    private static readonly IBrush Cyan = Vertical("#7DF4FF", "#24D6F2", "#0FA6DC"); // baixando
    private static readonly IBrush Amber = Vertical("#FFE08A", "#FFC24D", "#E89A16"); // convertendo (âmbar / dourado)
    private static readonly IBrush Green = Vertical("#B6F0B4", "#55E0A6", "#2BC088"); // concluído (verde-água / lima)
    private static readonly IBrush Muted = Vertical("#6C8794", "#516C79", "#3F5661"); // na fila / aguardando
    private static readonly IBrush Red = Vertical("#FF9AA0", "#F0636B", "#C63A42");
    private static readonly IBrush Gray = Vertical("#6A757C", "#525C63", "#414A50"); // cancelado

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        JobPhase.Downloading => Cyan,
        JobPhase.Converting => Amber,
        JobPhase.Done or JobPhase.DoneWithWarnings => Green,
        JobPhase.Failed => Red,
        JobPhase.Canceled => Gray,
        _ => Muted, // Queued / waiting
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}
