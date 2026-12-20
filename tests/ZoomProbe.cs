// Offscreen editor with generated 30-second WAVs. No mouse, audio device or profile access.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JohnBeClippin;

internal static class ZoomProbe
{
    const int Rate = History.Rate, Frames = Rate * 30;
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Until(Func<bool> done, string message)
    {
        var frame = new DispatcherFrame();
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += delegate { if (done() || clock.ElapsedMilliseconds > 10000) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(done(),message);
    }

    static void Click(StackPanel editor, string name)
    {
        var button = (Button)editor.FindName(name);
        Check(button.IsEnabled,name+" should be enabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static double Pixel(Wave wave, int frame)
    {
        return wave.ActualWidth * (frame - wave.ViewStart) / wave.ViewFrames;
    }

    // Inspect the actual moving line. An unchanged absolute time alone would
    // miss a marker still drawn in full-clip coordinates after zooming.
    static void CheckLine(Wave wave, int frame)
    {
        wave.UpdateLayout();
        var offset = VisualTreeHelper.GetOffset(wave);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(offset.X + wave.ActualWidth),
            (int)Math.Ceiling(offset.Y + wave.ActualHeight),96,96,PixelFormats.Pbgra32);
        bitmap.Render(wave);
        int x = (int)(offset.X + Pixel(wave,frame));
        int y = (int)(offset.Y + wave.ActualHeight/2);
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
        Check(pixel[2] >= 240 && pixel[1] >= 180 && pixel[1] < 210 && pixel[0] < 120,
            "Playback line did not follow the zoomed timeline");
    }

    static void Preview(Shell shell, StackPanel editor, Wave wave, Wave muted, short[] samples)
    {
        int start = wave.Start, count = wave.End - start, at = start + count/3;
        var expected = Clips.Selection(samples,start,count);
        var bytes = new byte[expected.Length*2];
        Buffer.BlockCopy(expected,0,bytes,0,bytes.Length);
        bool matched = false;
        shell.PlaybackOutput = (input,frames,report,cancel) =>
        {
            using (var output = new MemoryStream())
            {
                input.CopyTo(output);
                matched = frames == count && bytes.SequenceEqual(output.ToArray());
            }
            report(count/3);
            cancel.WaitHandle.WaitOne(10000);
        };
        Click(editor,"Preview");
        Until(() => wave.Playhead == at && muted.Playhead == at,"Both tracks report absolute playback time");
        Check(matched,"Zoomed preview must play the exact trimmed samples");
        CheckLine(wave,at);
        var ui = (FrameworkElement)shell.Window.Content;
        foreach (int width in new[] { 1420, 676 })
        {
            ui.Measure(new Size(width,820));
            ui.Arrange(new Rect(0,0,width,820));
            ui.UpdateLayout();
            Check(wave.Playhead == at && muted.Playhead == at && wave.Start == start && wave.End == start+count,
                "Resizing must leave Preview playing the same cut");
            CheckLine(wave,at);
        }
        muted.Wheel(muted.ActualWidth*.55,120,false);
        Check(wave.Playhead == at && muted.Playhead == at && wave.Start == start && wave.End == start+count,
            "Wheel zoom must leave Preview playing the same cut");
        CheckLine(muted,at);
        Click(editor,"Preview");
        Check(wave.Playhead == -1 && muted.Playhead == -1,"Stop hides both markers");
    }

    static void Run(Shell shell, Clip clip, short[] samples)
    {
        shell.Edit(clip);
        var ui = (FrameworkElement)shell.Window.Content;
        var editor = (StackPanel)shell.Window.FindName("Editor");
        var wave = (Wave)editor.FindName("Wave0");
        var muted = (Wave)editor.FindName("Wave1");
        Until(() => wave.HasPeaks && muted.HasPeaks,"Load both tracks");
        ui.Measure(new Size(676,820));
        ui.Arrange(new Rect(0,0,676,820));
        ui.UpdateLayout();
        Check(wave.ActualWidth > 0 && muted.ActualWidth > 0 && wave.ViewStart == 0 && wave.ViewFrames == Frames,
            "Open the full 30-second timeline");

        // Send a real WPF tunneling event through the nested ScrollViewers.
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        muted.RaiseEvent(wheel);
        Check(wheel.Handled && muted.ViewFrames < Frames && muted.ViewFrames == wave.ViewFrames,
            "The timeline consumes the wheel before the page scrolls");
        Click(editor,"ZoomFit");
        Click(editor,"ZoomIn");
        Check(wave.ViewFrames == Frames/2,"Zoom in control");
        Click(editor,"ZoomOut");
        Check(wave.ViewFrames == Frames,"Zoom out control");
        int start = 2288*441, end = 2413*441;
        wave.Start = start;
        wave.End = end;
        wave.Edited();
        Action aligned = delegate
        {
            Check(wave.ViewStart == muted.ViewStart && wave.ViewFrames == muted.ViewFrames &&
                wave.ViewStart >= 0 && wave.ViewFrames >= Rate/4 && wave.ViewStart+wave.ViewFrames <= Frames,
                "All views stay aligned and bounded");
            Check(wave.Start == start && wave.End == end && muted.Start == start && muted.End == end &&
                wave.IsSelected && !muted.IsSelected,"Zoom, pan and Fit must preserve the cut and mix");
        };

        // High-resolution wheel over a muted track. Four partial detents
        // should give exactly the same zoom as a single delta of 240.
        const double fraction = .78;
        for (int i=0; i<4; ++i) muted.Wheel(muted.ActualWidth*fraction,60,false);
        aligned();
        Check(Math.Abs(wave.ViewFrames - Frames/2) <= 2 &&
            Math.Abs(wave.ViewStart + fraction*wave.ViewFrames - fraction*Frames) <= 3,
            "Partial wheel events keep the time under the pointer anchored");
        wave.Wheel(wave.ActualWidth*fraction,240,false);
        Check(Math.Abs(wave.ViewFrames - Frames/4) <= 2 &&
            Math.Abs(wave.ViewStart + fraction*wave.ViewFrames - fraction*Frames) <= 4,
            "Zoom further into the original point");

        Click(editor,"ZoomIn");
        Check(Math.Abs(wave.ViewStart*2+wave.ViewFrames-start-end)<=1,"Zoom button centers the cut");
        ui.UpdateLayout();
        var bitmap = new RenderTargetBitmap(676,820,96,96,PixelFormats.Pbgra32);
        bitmap.Render(ui);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var f = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"zoom.png"))) encoder.Save(f);
        Click(editor,"ZoomOut");
        aligned();
        // Exact sub-pixel trim deltas must use the visible span. The source
        // samples themselves remain relative to the full track.
        Func<int,double> x = frame => Pixel(wave,frame);
        wave.BeginDrag(x(start));
        wave.EndDrag(x(start+117));
        start += 117;
        aligned();
        wave.BeginDrag(x(end));
        wave.EndDrag(x(end-219));
        end -= 219;
        aligned();
        int center = (start+end)/2;
        wave.BeginDrag(x(center));
        wave.EndDrag(x(center+357));
        start += 357;
        end += 357;
        aligned();
        Preview(shell,editor,wave,muted,samples);
        aligned();

        for (int i=0; i<32; i++) wave.Wheel(wave.ActualWidth*.5,120,false);
        Check(wave.ViewFrames == Rate/4,"Maximum zoom");
        for (int pass=0; pass<2; ++pass)
        {
            for (int i=0; i<1600; ++i)
            {
                int before = wave.ViewStart;
                muted.Wheel(muted.ActualWidth*.5,pass == 0 ? 120 : -120,true);
                aligned();
                if (wave.ViewStart == before) break;
            }
            Check(wave.ViewStart == (pass == 0 ? 0 : Frames-wave.ViewFrames),"Pan all the way to each end");
            ui.UpdateLayout();
        }
        for (int i=0; i<32; i++) wave.Wheel(wave.ActualWidth*.25,-120,false);
        Check(wave.ViewStart == 0 && wave.ViewFrames == Frames,"Zoom out to the entire clip");
        aligned();
        wave.Wheel(0,240,false);
        Check(wave.ViewStart == 0 && wave.ViewFrames == Frames/2,"Left-edge zoom");
        Click(editor,"ZoomFit");
        Check(wave.ViewStart == 0 && wave.ViewFrames == Frames,"Fit returns to the whole clip");
        aligned();
        wave.Wheel(wave.ActualWidth,240,false);
        Check(wave.ViewStart+wave.ViewFrames == Frames && wave.ViewFrames == Frames/2,"Right-edge zoom");
        shell.Edit(clip);
        var next = (Wave)editor.FindName("Wave0");
        Until(() => next.HasPeaks,"Reopen the clip");
        Check(next.ViewStart == 0 && next.ViewFrames == Frames,"No zoom state leaks to a freshly opened editor");
    }

    [STAThread]
    static int Main()
    {
        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string root = Path.Combine(home,"ZoomProbe-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var shell = new Shell(new Settings { Folder=root },true);
            string[] paths = { Path.Combine(root,"PC audio.wav"), Path.Combine(root,"App - Discord.wav") };
            var samples = new short[Frames*2];
            var voice = new short[samples.Length];
            for (int i=0; i<samples.Length; i++)
            {
                double t = i/(2.0*Rate);
                double pulse = Math.Max(0,Math.Cos(3.8*t)+.4) * (.5 + .5*Math.Cos(17*t));
                voice[i] = (short)(Math.Sin(i*.023)*14000*pulse);
                samples[i] = (short)(voice[i] + Math.Sin(i*.041)*9700*Math.Pow(Math.Abs(Math.Cos(5*t)),6));
            }
            Clips.WriteWave(paths[0],samples);
            Clips.WriteWave(paths[1],voice);
            Run(shell,new Clip { Folder=root, Tracks=paths },samples);
            shell.Window.Close();
            app.Shutdown();
            Console.WriteLine("Zoom, cursor anchoring, pan, Fit, trim, synced tracks, exact preview and marker pixels passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && String.Equals(Path.GetDirectoryName(root),home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(root).StartsWith("ZoomProbe-",StringComparison.Ordinal))
                Directory.Delete(root,true);
        }
    }
}
