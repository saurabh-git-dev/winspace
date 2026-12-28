using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using WinSpace.Core;

namespace WinSpace;

public partial class App : Application
{
    private Mutex? _singleInstance;

    public static AppController Controller { get; private set; } = null!;

    private async System.Threading.Tasks.Task CheckWriter()
    {
        try
        {
            if (!LocalWriter.IsDownloaded)
            {
                Log.Info("check-writer: model not downloaded");
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var result = await LocalWriter.ImproveAsync("He go to the office every day and he dont like the new chairs.", System.Threading.CancellationToken.None);
            var memory = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 / 1048576;
            Log.Info($"check-writer: {(result is null ? "no result" : "ok")} in {sw.ElapsedMilliseconds} ms, {memory} MB; " + (result ?? ""));
            LocalWriter.Unload();
            Log.Info($"check-writer: after unload {System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            Shutdown();
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception);
            args.Handled = true;
        };

        if (Array.IndexOf(e.Args, "--check-writer") >= 0)
        {
            // Runs the writing model once on a made-up sentence, logs the timing, then exits (checks an install).
            _ = CheckWriter();
            return;
        }

        var snapshot = Array.IndexOf(e.Args, "--snapshot");
        if (snapshot >= 0)
        {
            // Renders the windows to PNG files, then exits. Made-up demo data (safe for docs/), or with --real your own setup.
            var dir = snapshot + 1 < e.Args.Length && !e.Args[snapshot + 1].StartsWith("--") ? e.Args[snapshot + 1] : Directory.GetCurrentDirectory();
            try
            {
                Controller = new AppController();
                Controller.RenderSnapshots(dir, real: Array.IndexOf(e.Args, "--real") >= 0, light: Array.IndexOf(e.Args, "--light") >= 0);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            finally
            {
                Shutdown();
            }
            return;
        }

        var fixText = Array.IndexOf(e.Args, "--fix-text");
        if (fixText >= 0 && fixText + 2 < e.Args.Length)
        {
            // Self-check of the spell checker: WinSpace.exe --fix-text "some text" out.txt
            Controller = new AppController();
            File.WriteAllText(e.Args[fixText + 2], Controller.CorrectForTest(e.Args[fixText + 1]));
            Shutdown();
            return;
        }

        var recordTest = Array.IndexOf(e.Args, "--record-test");
        if (recordTest >= 0 && recordTest + 2 < e.Args.Length)
        {
            // Self-check of the recorder: WinSpace.exe --record-test 3 out.mp4 records a centred area of the primary display.
            // Add "window" to record the frontmost app window, or "all" for all displays.
            RecordTest(int.Parse(e.Args[recordTest + 1]), e.Args[recordTest + 2], recordTest + 3 < e.Args.Length ? e.Args[recordTest + 3] : "area");
            return;
        }

        var typingTest = Array.IndexOf(e.Args, "--typing-test");
        if (typingTest >= 0 && typingTest + 1 < e.Args.Length)
        {
            // Self-check of search while typing: WinSpace.exe --typing-test report [ms between keys]
            try
            {
                Controller = new AppController();
                Controller.TypingTest(e.Args[typingTest + 1], typingTest + 2 < e.Args.Length ? int.Parse(e.Args[typingTest + 2]) : 90);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            finally
            {
                Shutdown();
            }
            return;
        }

        if (Array.IndexOf(e.Args, "--usage-test") >= 0)
        {
            // Self-check of the CPU | Memory | GPU meters: two readings a second apart, logged.
            using var monitor = new SystemMonitor();
            Thread.Sleep(1000);
            Log.Info("usage test: " + Core.SystemUsage.Describe(monitor.Sample()).Replace('\n', ' '));
            Thread.Sleep(1000);
            Log.Info("usage test: " + Core.SystemUsage.Describe(monitor.Sample()).Replace('\n', ' '));
            Shutdown();
            return;
        }

        _singleInstance = new Mutex(true, "WinSpace.SingleInstance", out var created);
        if (!created)
        {
            Shutdown();
            return;
        }

        Controller = new AppController();
        Controller.Start();
    }

    private async void RecordTest(int seconds, string file, string mode)
    {
        if (mode is "window" or "all" or "across")
        {
            try
            {
                ScreenRecorder recorder;
                string what;
                if (mode == "window")
                {
                    var window = WindowList.FrontToBack()[0];
                    what = $"window \"{window.Title}\" {window.Bounds.Width}×{window.Bounds.Height}";
                    recorder = ScreenRecorder.StartWindow(window.Handle, 30, true, Path.GetFullPath(file));
                }
                else
                {
                    var displays = System.Windows.Forms.Screen.AllScreens.Select(s =>
                    {
                        var b = s.Bounds;
                        var center = new Native.POINT { X = b.X + b.Width / 2, Y = b.Y + b.Height / 2 };
                        return (Native.MonitorFromPoint(center, Native.MONITOR_DEFAULTTONEAREST), new PixelRect(b.X, b.Y, b.Width, b.Height));
                    }).ToList();
                    var all = RecordingMath.Union(displays.Select(d => d.Item2));
                    if (mode == "across")
                    {
                        // A box over the middle of all displays: crosses the join between two side-by-side displays.
                        var box = new PixelRect(all.X + all.Width / 2 - 800, all.Y + all.Height / 2 - 400, 1600, 800);
                        what = $"area across displays {box.X},{box.Y} {box.Width}×{box.Height}";
                        recorder = ScreenRecorder.StartRegion(displays, box, 30, true, Path.GetFullPath(file));
                    }
                    else
                    {
                        what = "all screens " + string.Join(" + ", displays.Select(d => $"{d.Item2.Width}×{d.Item2.Height}"));
                        recorder = ScreenRecorder.StartScreens(displays, 30, true, Path.GetFullPath(file));
                    }
                }
                if (mode == "across")
                {
                    // Halfway, move the box left onto one display: the video should show the new place at once.
                    await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(seconds / 2.0));
                    var all = RecordingMath.Union(System.Windows.Forms.Screen.AllScreens.Select(s => new PixelRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)));
                    var box = new PixelRect(all.X + all.Width / 2 - 800, all.Y + all.Height / 2 - 400, 1600, 800);
                    recorder.MoveTo(RecordingMath.Move(box, -700, 0, all));
                    await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(seconds / 2.0));
                }
                else await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(seconds));
                await recorder.StopAsync();
                Log.Info($"record test ({what}): {recorder.Frames} frames, canvas {recorder.Area.Width}×{recorder.Area.Height}, {new FileInfo(file).Length} bytes");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            finally
            {
                Shutdown();
            }
            return;
        }

        try
        {
            var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            var monitor = Native.MonitorFromPoint(new Native.POINT { X = screen.X + 1, Y = screen.Y + 1 }, Native.MONITOR_DEFAULTTONEAREST);
            var area = RecordingMath.Fit(new PixelRect(screen.Width / 4, screen.Height / 4, screen.Width / 2, screen.Height / 2), screen.Width, screen.Height);
            // The real controls, Ready first and then started, so a mistake in building them shows up here.
            var screenRect = new PixelRect(screen.X, screen.Y, screen.Width, screen.Height);
            var hud = new RecordingHud(() => { }, () => { }, () => { }, (_, _) => { }, () => true,
                new PixelRect(screen.X + area.X, screen.Y + area.Y, area.Width, area.Height), screenRect, followMouse: true,
                micOn: false, speakersOn: false, recordKey: "Ctrl+Alt+X", label: "Area · Display 1");
            hud.Show();
            await System.Threading.Tasks.Task.Delay(300);
            var hudHandle = new System.Windows.Interop.WindowInteropHelper(hud).Handle;
            Native.GetWindowRect(hudHandle, out var hr);
            Log.Info($"record test: ready controls at {hr.Left},{hr.Top} size {hr.Right - hr.Left}×{hr.Bottom - hr.Top} (area top {screen.Y + area.Y})");
            var recorder = ScreenRecorder.Start(monitor, area, 30, true, Path.GetFullPath(file));
            hud.Attach(recorder);
            await System.Threading.Tasks.Task.Delay(200);
            Native.GetWindowRect(hudHandle, out hr);
            Log.Info($"record test: recording controls at {hr.Left},{hr.Top} size {hr.Right - hr.Left}×{hr.Bottom - hr.Top}");
            // Sound on for the first half (unless --no-sound), then a pause of a second (left out of the video).
            var notes = "";
            var sound = Array.IndexOf(Environment.GetCommandLineArgs(), "--no-sound") < 0;
            if (sound) try { recorder.SetSpeakers(true); } catch (Exception ex) { notes += " speakers: " + ex.Message; }
            if (sound) try { recorder.SetMic(true); } catch (Exception ex) { notes += " mic: " + ex.Message; }
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(seconds / 2.0));
            recorder.Pause();
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(1));
            recorder.Resume();
            if (sound) recorder.SetMic(false);
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(seconds / 2.0));
            hud.Close();
            await recorder.StopAsync();
            Log.Info($"record test: {recorder.Frames} frames, {area.Width}×{area.Height}, {new FileInfo(file).Length} bytes, elapsed {recorder.Elapsed.TotalSeconds:0.0}s;{notes}");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Controller?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    // Shared click handler for every tile template in App.xaml.
    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TileViewModel tile })
            Controller.Run(tile);
    }

    // The folder button on a code project's chip: open the project folder in Explorer.
    private void TileFolder_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: TileViewModel tile })
            Controller.OpenInExplorer(tile.Path);
    }
}

internal static class Log
{
    /// <summary>A short note for diagnosing things that didn't work but aren't errors.</summary>
    public static void Info(string message)
    {
        try
        {
            Directory.CreateDirectory(ConfigStore.DefaultDirectory);
            File.AppendAllText(Path.Combine(ConfigStore.DefaultDirectory, "winspace.log"), $"{DateTime.Now:s} info: {message}\n");
        }
        catch
        {
            // Logging must never crash the app.
        }
    }

    public static void Error(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(ConfigStore.DefaultDirectory);
            File.AppendAllText(Path.Combine(ConfigStore.DefaultDirectory, "winspace.log"), $"{DateTime.Now:s} {ex}\n\n");
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}
