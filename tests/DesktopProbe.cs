// Requires an interactive Windows desktop. Global registration + WM_HOTKEY,
// hidden window, synthetic replay only. Never sends keystrokes to other apps.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using JohnBeClippin;

internal static class DesktopProbe
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);

    static void Pump(Func<bool> ready)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(30) };
        int n=0;
        t.Tick += delegate { if (ready() || ++n > 240) frame.Continue=false; };
        t.Start();
        Dispatcher.PushFrame(frame);
        t.Stop();
        if (!ready()) throw new TimeoutException("Windows desktop operation timed out");
    }

    static void Check(bool test, string message)
    {
        if (!test) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }

    [STAThread]
    static int Main()
    {
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string folder = Path.Combine(home, "DesktopTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var application = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var config = new Settings { SaveSound="Off", Hotkey=0x87 | 512 | 1024, Seconds=2, Folder=folder, Separate=false };
            var s = new Shell(config,false);
            var w = s.Window;
            w.ShowActivated=false;
            w.ShowInTaskbar=false;
            w.Opacity=0;
            application.MainWindow = w;
            var handle = new WindowInteropHelper(w).EnsureHandle();
            Check(handle != IntPtr.Zero,"Create real window and tray");
            Check(!w.IsVisible,"Launch directly in the tray at sign-in");
            Check(!Shortcuts.Register(handle,93,config.Hotkey),"Hotkey reserved");
            Pump(() => s.Audio.Pc.Ready || s.Audio.Pc.Error != null);
            Check(s.Audio.Pc.Ready && s.Audio.Mic==null,"PC started with mic off");
            s.Restore();
            Check(w.IsVisible,"Open a background instance");
            ((Button)w.FindName("Minimize")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!w.IsVisible && s.Audio.Pc.Ready,"Minimize keeps capturing");
            ((Button)w.FindName("Pause")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(s.Audio.Mic==null && s.Audio.Pc==null,"Drop original streams");
            // Entirely synthetic audio and fake time marks for the save.
            var pc = new Channel(-2,"PC audio",null,2,null) { Ready=true };
            s.Audio.Pc = pc;
            s.Audio.Since = History.Now;
            s.Audio.Paused = false;
            short[] data = new short[8820];
            for (int i=0;i<data.Length;i++) data[i]=(short)(5000*Math.Sin(i*.2));
            long stamp = History.Now;
            pc.Accept((long)(stamp*10000000.0/44100),data,4410);
            Thread.Sleep(180);
            Check(PostMessage(handle,0x312,(IntPtr)81,(IntPtr)(6 | (0x87 << 16))),"Dispatch WM_HOTKEY");
            Pump(() => Clip.Recent(folder).Any(c=>File.Exists(c.MainMp3)));
            var clip = Clip.Recent(folder).Single();
            Check(Clips.Audible(Clips.ReadWave(clip.Tracks[0])),"Hidden hotkey exported WAV and MP3");
            s.Restore();
            Check(w.IsVisible,"Restore");
            w.Close();
            application.Shutdown();
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(folder) && Path.GetDirectoryName(folder) == home.TrimEnd('\\') &&
                Path.GetFileName(folder).StartsWith("DesktopTest-",StringComparison.Ordinal))
                Directory.Delete(folder,true);
        }
    }
}
