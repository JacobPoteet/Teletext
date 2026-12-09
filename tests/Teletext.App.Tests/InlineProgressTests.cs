using Teletext.App.Mvvm;

namespace Teletext.App.Tests;

public class InlineProgressTests
{
    [Fact]
    public async Task A_report_from_a_pool_thread_goes_back_through_the_creating_context_in_order()
    {
        var context = new RecordingContext();
        var seen = new List<int>();
        SynchronizationContext.SetSynchronizationContext(context);
        IProgress<int> progress;
        try
        {
            progress = new InlineProgress<int>(seen.Add);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(null);
        }

        await Task.Run(() =>
        {
            progress.Report(1);
            progress.Report(2);
        });

        Assert.Equal([1, 2], seen);
        Assert.Equal(2, context.Sends);
    }

    private sealed class RecordingContext : SynchronizationContext
    {
        public int Sends { get; private set; }

        public override void Send(SendOrPostCallback d, object? state)
        {
            Sends++;
            d(state);
        }
    }
}
