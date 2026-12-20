// Exercise the editor offscreen with generated audio, without touching the user's
// recordings, mouse, audio devices or saved settings.
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JohnBeClippin;

internal static class ResizeProbe
{
    const int Rate = History.Rate;

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void Arrange(Window window, int width, int height)
    {
        window.Width = width;
        window.Height = height;
        // An unshown window has no native layout pass. Arrange its real content
        // at the requested size, including the scroll viewer and track controls.
        var ui = (FrameworkElement)window.Content;
        ui.Measure(new Size(window.Width,window.Height));
        ui.Arrange(new Rect(0,0,window.Width,window.Height));
        ui.UpdateLayout();
    }

    static double X(Wave wave, int frame)
    {
        return wave.ActualWidth * (frame-wave.ViewStart) / wave.ViewFrames;
    }

    // Count the actual drawn geometry so stretching a fixed-resolution picture
    // cannot pass as more time detail.
    static int DrawnShapes(Drawing drawing)
    {
        var group = drawing as DrawingGroup;
        if (group == null) return drawing is GeometryDrawing ? 1 : 0;
        int count = 0;
        foreach (Drawing child in group.Children) count += DrawnShapes(child);
        return count;
    }

    static void CheckOverlay(Wave wave)
    {
        // Frame numbers alone won't catch a stale drawing at the previous width.
        var offset = VisualTreeHelper.GetOffset(wave);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(offset.X+wave.ActualWidth),
            (int)Math.Ceiling(offset.Y+wave.ActualHeight),96,96,PixelFormats.Pbgra32);
        bitmap.Render(wave);
        var pixel = new byte[4];
        foreach (int frame in new[] { wave.Start, wave.End, 18*Rate })
        {
            var x = (int)(offset.X+X(wave,frame));
            var y = (int)(offset.Y+wave.ActualHeight/2);
            bitmap.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
            if (frame == 18*Rate)
                Check(pixel[2] >= 240 && pixel[1] >= 180 && pixel[1] < 210 && pixel[0] < 120,
                    "The playhead must move with the resized waveform");
            else
                Check(pixel[0] >= 240 && pixel[1] >= 240 && pixel[2] >= 240,
                    "A trim grip was left at its previous position");
        }
    }

    static void Run(Shell shell, Clip clip)
    {
        var window = shell.Window;
        Check(window.ResizeMode == ResizeMode.CanResize || window.ResizeMode == ResizeMode.CanResizeWithGrip,
            "The window must allow resizing");
        shell.Edit(clip);
        var editor = (StackPanel)window.FindName("Editor");
        var pc = (Wave)editor.FindName("Wave0");
        var app = (Wave)editor.FindName("Wave1");
        var fine = (Wave)editor.FindName("Detail");
        var frame = new DispatcherFrame();
        int ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += delegate { if ((pc.HasPeaks && app.HasPeaks) || ++ticks > 1000) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(pc.HasPeaks && app.HasPeaks && fine.HasPeaks,"Load both tracks and fine trim");
        Arrange(window,676,820);
        double initial = pc.ActualWidth, initialFine = fine.ActualWidth;
        Check(initial > 300 && initialFine > initial,"Missing waveform at the original width");

        int compact = DrawnShapes(VisualTreeHelper.GetDrawing(pc));
        Check(compact >= 119,"Compact waveform bars");
        int start = 17*Rate, end = 19*Rate;
        pc.Start = start;
        pc.End = end;
        pc.Edited();
        app.Wheel(app.ActualWidth/2,480,false);
        fine.Wheel(fine.ActualWidth/2,240,false);
        pc.ShowPosition(18*Rate);
        foreach (int width in new[] { 1100, 1600, 843, 1281, 2293, 1023, 1025, 676 })
        {
            Arrange(window,width,width == 843 ? 500 : width == 2293 ? 912 : 820);
            if (width >= 1100)
                Check(DrawnShapes(VisualTreeHelper.GetDrawing(pc)) > compact*1.8,
                      "Wide waveform must show more audio detail");
            var preview = (Button)editor.FindName("Preview");
            var export = (Button)editor.FindName("Export");
            Check(export.ActualWidth > 210 && export.ActualWidth < 740 &&
                  export.TranslatePoint(new Point(export.ActualWidth,0),editor).X <= editor.ActualWidth &&
                  preview.TranslatePoint(new Point(preview.ActualWidth,0),editor).X <= editor.ActualWidth,
                  "Playback and export must fit across the layout change");
            Check(Math.Abs(pc.ActualWidth-app.ActualWidth) < 1 &&
                Math.Abs(pc.TranslatePoint(new Point(),editor).X-app.TranslatePoint(new Point(),editor).X) < 1,
                "Track timelines must share an origin and width");
            Check(pc.ActualWidth >= initial + (width-676)*.8 && fine.ActualWidth >= initialFine + (width-676)*.8,
                "Extra width must reach both timeline and fine trim");
            if (width == 676)
                Check(Math.Abs(pc.ActualWidth-initial) < 1 && Math.Abs(fine.ActualWidth-initialFine) < 1,
                    "Restore the original layout after shrinking");
            Check(pc.ViewFrames == 9*Rate && pc.ViewStart == 27*Rate/2 &&
                app.ViewFrames == pc.ViewFrames && app.ViewStart == pc.ViewStart &&
                fine.ViewFrames == 6*Rate && fine.ViewStart == 3*Rate,"Preserve both zoom levels and offsets");
            Check(pc.Start == start && pc.End == end && app.Start == start && app.End == end &&
                pc.IsSelected && !app.IsSelected,"Preserve the selection and mix on resize");
            CheckOverlay(pc);

            // Trim across both views, including changes smaller than one pixel.
            pc.BeginDrag(X(pc,start));
            start += 37;
            pc.EndDrag(X(pc,start));
            fine.BeginDrag(X(fine,fine.End));
            end -= 23;
            fine.EndDrag(X(fine,end-12*Rate));
            Check(pc.Start == start && pc.End == end && app.Start == start && app.End == end &&
                fine.Start == start-12*Rate && fine.End == end-12*Rate,
                "Resized trim handles must land on the requested sample in every track");
        }
    }

    [STAThread]
    static int Main()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ResizeProbe-"+Guid.NewGuid().ToString("N"));
        string[] tracks = { Path.Combine(root,"PC audio.wav"),Path.Combine(root,"App - Discord.wav") };
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Directory.CreateDirectory(root);
            var pcm = new short[36*Rate*2];
            for (int i = 0; i < pcm.Length; i += 62) pcm[i] = pcm[i+1] = (short)(18000*Math.Sin(i*.017));
            foreach (string track in tracks) Clips.WriteWave(track,pcm);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var shell = new Shell(new Settings { Folder = root },true);
            try { Run(shell,new Clip { Folder = root, Tracks = tracks }); }
            finally { shell.Window.Close(); }
            Console.WriteLine("Resize passed for synchronized tracks, zoom, playhead, fine trim and sample-accurate drags.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            app.Shutdown();
            foreach (string track in tracks) File.Delete(track);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }
}
