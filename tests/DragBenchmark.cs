// Offscreen editor benchmark. Run as the DragBenchmark entry point with the
// same flags as EditorStress. Times describe CPU work and a synchronous WPF
// software render of the first waveform, not the display's refresh rate.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JohnBeClippin;

internal static class DragBenchmark
{
    const int Frames = 30 * History.Rate;
    const int Samples = 81;
    const double Scale = 1.5;

    static string MakeTrack(string root, int lane)
    {
        string name = lane == 0 ? "PC audio" : lane == 1 ? "App - Discord" : "App - Test " + lane;
        string path = Path.Combine(root,name + ".wav");
        var data = new short[Frames*2];
        for (int i=0; i<Frames; i+=53)
        {
            double t = i/(double)History.Rate;
            short sample = (short)(Math.Max(0,Math.Sin(1.8*t+lane)) * (17000 + 12000*Math.Cos(13*t)));
            data[i*2] = data[i*2+1] = sample;
        }
        Clips.WriteWave(path,data);
        return path;
    }

    static void WaitForPeaks(Wave[] waves)
    {
        var frame = new DispatcherFrame();
        var timeout = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += delegate
        {
            if (waves.All(w => w.HasPeaks) || timeout.ElapsedMilliseconds >= 15000) frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        if (!waves.All(w => w.HasPeaks)) throw new Exception("Timed out loading benchmark tracks");
    }

    static string Times(long[] ticks)
    {
        Array.Sort(ticks);
        return String.Format("{0:F3}/{1:F3}",ticks[Samples/2]*1000.0/Stopwatch.Frequency,
            ticks[(Samples-1)*95/100]*1000.0/Stopwatch.Frequency);
    }

    static void CheckGrip(RenderTargetBitmap bitmap, double x)
    {
        // Sample the middle of the white trim handle after timing. A missing
        // or frozen overlay would otherwise look like a performance win.
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)(Scale*x),bitmap.PixelHeight/2,1,1),pixel,4,0);
        if (pixel[0] < 240 || pixel[1] < 240 || pixel[2] < 240)
            throw new Exception("The rendered trim handle failed to follow the selection");
    }

    static void Run(Shell shell, Clip clip)
    {
        shell.Edit(clip);
        var editor = (StackPanel)shell.Window.FindName("Editor");
        var waves = Enumerable.Range(0,clip.Tracks.Length).Select(i => (Wave)editor.FindName("Wave"+i)).ToArray();
        WaitForPeaks(waves);
        var ui = (FrameworkElement)shell.Window.Content;
        ui.Measure(new Size(676,820));
        ui.Arrange(new Rect(0,0,676,820));
        ui.UpdateLayout();
        var wave = waves[0];
        if (!wave.IsSelected || wave.ActualWidth < 300) throw new Exception("Missing PC audio lane");
        // RenderTargetBitmap retains the lane's offset within its DockPanel.
        var offset = VisualTreeHelper.GetOffset(wave);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling((offset.X+wave.ActualWidth)*Scale),
            (int)Math.Ceiling((offset.Y+wave.ActualHeight)*Scale),96*Scale,96*Scale,PixelFormats.Pbgra32);
        var layout = new long[Samples];
        var total = new long[Samples];
        // Warm up, then sweep the entire clip and back while preserving the 4.9 s cut.
        const int half = Samples/2;
        for (int i=-4; i<Samples; i++)
        {
            int step = i <= half ? Math.Abs(i) : 2*half-i;
            int start = (Frames-Clips.Limit)*step/half;
            bitmap.Clear();
            long before = Stopwatch.GetTimestamp();
            wave.Start = start;
            wave.End = start + Clips.Limit;
            wave.Edited();
            ui.UpdateLayout();
            long arranged = Stopwatch.GetTimestamp();
            bitmap.Render(wave);
            long rendered = Stopwatch.GetTimestamp();
            if (i >= 0)
            {
                layout[i] = arranged - before;
                total[i] = rendered - before;
            }
            CheckGrip(bitmap,offset.X + Math.Max(2,wave.ActualWidth*start/Frames));
            CheckGrip(bitmap,offset.X + Math.Min(wave.ActualWidth-2,wave.ActualWidth*(start+Clips.Limit)/Frames));
            if (waves.Any(w => w.Start != start || w.End != start + Clips.Limit))
                throw new Exception("A lane fell behind the trim selection");
        }
        Console.WriteLine("{0} tracks, {1} frames, 150% DPI, median/p95 ms: edit+layout {2}, including PC lane render {3}",
            waves.Length,Samples,Times(layout),Times(total));
    }

    [STAThread]
    static int Main()
    {
        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string root = Path.GetFullPath(Path.Combine(home,"DragBenchmark-"+Guid.NewGuid().ToString("N")));
        try
        {
            Directory.CreateDirectory(root);
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var shell = new Shell(new Settings { Folder=root },true);
            var files = Enumerable.Range(0,12).Select(i => MakeTrack(root,i)).ToArray();
            Run(shell,new Clip { Folder=root, Tracks=files.Take(2).ToArray() });
            Run(shell,new Clip { Folder=root, Tracks=files });
            shell.Window.Close();
            app.Shutdown();
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && String.Equals(Path.GetDirectoryName(root),home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(root).StartsWith("DragBenchmark-",StringComparison.Ordinal))
                Directory.Delete(root,true);
        }
    }
}
