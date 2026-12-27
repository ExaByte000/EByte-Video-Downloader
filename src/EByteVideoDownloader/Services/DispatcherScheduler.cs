using System.Windows.Threading;

namespace EByteVideoDownloader.Services;

internal sealed class DispatcherScheduler : IScheduler
{
    public void After(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }
}
