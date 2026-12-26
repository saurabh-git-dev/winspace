using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinSpace;

/// <summary>
/// Loads shell icons on its own background thread, so typing never waits on Windows' icon code
/// (which can take a second or more the first time a file type's handler loads). Results come back on the UI thread.
/// Starting a new batch drops what's left of the old one: those rows are gone anyway.
/// </summary>
internal static class IconLoader
{
    private static readonly BlockingCollection<(int Batch, Func<ImageSource?> Load, Action<ImageSource?> Done)> Queue = new();
    private static int _batch;
    private static Dispatcher? _ui;

    static IconLoader()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "icon-loader", Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA); // shell icon interfaces want an STA
        thread.Start();
    }

    /// <summary>Starts a new batch; anything still queued from earlier batches is skipped.</summary>
    public static int NewBatch() => Interlocked.Increment(ref _batch);

    /// <summary>Queues one icon. <paramref name="done"/> runs on the UI thread with the icon (or null).</summary>
    public static void Add(int batch, Func<ImageSource?> load, Action<ImageSource?> done)
    {
        _ui ??= System.Windows.Application.Current.Dispatcher;
        Queue.Add((batch, load, done));
    }

    private static void Run()
    {
        foreach (var (batch, load, done) in Queue.GetConsumingEnumerable())
        {
            if (batch != Volatile.Read(ref _batch)) continue; // you've typed on
            ImageSource? icon;
            try
            {
                icon = load(); // frozen, so safe to hand to the UI thread
            }
            catch (Exception)
            {
                icon = null;
            }
            if (icon is not null) _ui?.BeginInvoke(DispatcherPriority.Background, () => done(icon));
        }
    }
}
