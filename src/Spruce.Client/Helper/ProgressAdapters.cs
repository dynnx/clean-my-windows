using Spruce.Ipc;

namespace Spruce.Client.Helper;

/// <summary>IProgress that runs on the reporting thread (the view-models' UiProgress marshals to the UI itself).</summary>
internal sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

internal static class Progresses
{
    /// <summary>Helper progress → 0..1 for a sub-range. Unknown fractions keep the last value; nothing goes backwards.</summary>
    public static IProgress<ProgressMessage> Fraction(Action<double, string?> report, double from = 0, double to = 1)
    {
        var last = 0.0;
        var gate = new Lock();
        return new SyncProgress<ProgressMessage>(p =>
        {
            double v;
            lock (gate)
            {
                if (p.Fraction is { } f) last = Math.Max(last, Math.Clamp(f, 0, 1));
                v = from + (to - from) * last;
            }
            report(v, p.Detail);
        });
    }
}
