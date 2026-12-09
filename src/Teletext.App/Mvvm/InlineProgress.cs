namespace Teletext.App.Mvvm;

/// <summary>
/// Reports on the thread that made it, before the work goes on. Core awaits with
/// ConfigureAwait(false), so a report can arrive on a pool thread; this sends it back to the UI
/// thread and waits, which keeps reports in order. <see cref="Progress{T}"/> posts instead, which
/// leaves the last report racing the summary line it should come before.
/// </summary>
public sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;

    public void Report(T value)
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            report(value);
        }
        else
        {
            _context.Send(_ => report(value), null);
        }
    }
}
