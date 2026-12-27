// Requires an interactive Windows desktop. Global registration + WM_HOTKEY,
// hidden window, synthetic replay only. Never sends keystrokes to other apps.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using JohnBeClippin;

internal static class DesktopProbe
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);

    static int Hit(IntPtr handle, FrameworkElement element, double x, double y)
    {
        var p = element.PointToScreen(new Point(x,y));
        int coords = ((int)Math.Round(p.X) & 65535) | ((int)Math.Round(p.Y) << 16);
        return SendMessage(handle,0x84,IntPtr.Zero,(IntPtr)coords).ToInt32(); // WM_NCHITTEST
    }

    static void SizeWindow(Shell shell, IntPtr handle)
    {
        var w = shell.Window;
        var max = (Button)w.FindName("Maximize");
        w.UpdateLayout();
        var view = (FrameworkElement)w.Content;
        double right = view.ActualWidth-2, bottom = view.ActualHeight-2;
        double midX = right/2, midY = bottom/2;
        int[] hits = {
            Hit(handle,view,2,2), Hit(handle,view,midX,2), Hit(handle,view,right,2),
            Hit(handle,view,2,midY), Hit(handle,view,right,midY),
            Hit(handle,view,2,bottom), Hit(handle,view,midX,bottom), Hit(handle,view,right,bottom)
        };
        Check(hits.SequenceEqual(new[] {13,12,14,10,11,16,15,17}),"Native resize hits " + String.Join(",",hits));
        Check(Hit(handle,view,midX,32)==2,"Draggable native title bar");
        foreach (string name in new[] {"Folder","Preferences","Minimize","Maximize","Exit"})
        {
            var button = (Button)w.FindName(name);
            Check(Hit(handle,button,button.ActualWidth/2,button.ActualHeight/2)==1,"Clickable " + name);
        }
        w.Width = Math.Min(SystemParameters.WorkArea.Width,980);
        w.Height = Math.Min(SystemParameters.WorkArea.Height,610);
        w.UpdateLayout();
        double width = w.ActualWidth, height = w.ActualHeight;
        max.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(() => w.WindowState == WindowState.Maximized);
        CheckBounds(w,handle);
        ((Button)w.FindName("Minimize")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!w.IsVisible,"Minimize from maximized");
        // WPF requires ShowActivated for Show() while maximized.
        w.ShowActivated = true;
        shell.Restore();
        Pump(() => w.IsVisible && w.WindowState==WindowState.Maximized);
        max.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(() => w.WindowState==WindowState.Normal);
        Check(Math.Abs(w.ActualWidth-width)<1 && Math.Abs(w.ActualHeight-height)<1,"Restore previous size after tray round trip");
        // Exercise the native double-click route on our own hidden title bar.
        SendMessage(handle,0xA3,(IntPtr)2,IntPtr.Zero);
        Pump(() => w.WindowState==WindowState.Maximized);
        CheckBounds(w,handle);
        SendMessage(handle,0xA3,(IntPtr)2,IntPtr.Zero);
        Pump(() => w.WindowState==WindowState.Normal);
        Check(Math.Abs(w.ActualWidth-width)<1,"Double-click to maximize and restore");
    }

    static void CheckBounds(Window w, IntPtr handle)
    {
        var view = (FrameworkElement)w.Content;
        var area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var tl = view.PointToScreen(new Point());
        var br = view.PointToScreen(new Point(view.ActualWidth,view.ActualHeight));
        Console.WriteLine("Work area {0}, content {1} - {2}",area,tl,br);
        Check(Math.Abs(tl.X-area.Left) <= 2 && Math.Abs(tl.Y-area.Top) <= 2 &&
              Math.Abs(br.X-area.Right) <= 2 && Math.Abs(br.Y-area.Bottom) <= 2,
              "Maximize respects the taskbar and keeps all edges visible");
    }

    static void RememberSize(string root)
    {
        var prefs = Settings.Load(root,root);
        prefs.Folder = root;
        var w = new Shell(prefs,true).Window;
        w.Opacity=0;
        w.ShowInTaskbar=false;
        w.ShowActivated=false;
        w.Show();
        int width = (int)Math.Min(SystemParameters.WorkArea.Width,987);
        int height = (int)Math.Min(SystemParameters.WorkArea.Height-10,629);
        w.Width = width;
        w.Height = height;
        Pump(() => Math.Abs(w.ActualWidth-width)<1 && Math.Abs(w.ActualHeight-height)<1);
        Pump(() => File.Exists(prefs.StoragePath));
        var saved = Settings.Load(root,root);
        Check(saved.WindowWidth==width && saved.WindowHeight==height && !saved.WindowMaximized,"Remember resized dimensions");
        w.WindowState = WindowState.Maximized;
        Pump(() => w.WindowState==WindowState.Maximized);
        w.Close();
        saved = Settings.Load(root,root);
        Check(saved.WindowWidth==width && saved.WindowHeight==height && saved.WindowMaximized,"Preserve restore size on exit");
        var shell = new Shell(saved,true);
        w = shell.Window;
        w.Opacity=0;
        w.ShowInTaskbar=false;
        var handle = new WindowInteropHelper(w).EnsureHandle();
        Check(!w.IsVisible,"No window at tray startup with a saved maximized state");
        shell.Restore();
        Pump(() => w.IsVisible && w.WindowState==WindowState.Maximized);
        CheckBounds(w,handle);
        w.WindowState = WindowState.Normal;
        Pump(() => w.WindowState==WindowState.Normal);
        Console.WriteLine("Restored {0} x {1}",w.ActualWidth,w.ActualHeight);
        Check(Math.Abs(w.ActualWidth-width)<1 && Math.Abs(w.ActualHeight-height)<1,"Restore dimensions across restart");
        w.Close();
        Check(!Settings.Load(root,root).WindowMaximized,"Persist restore on immediate exit");
    }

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
            int checks = 0, due = 0;
            var delay = new TaskCompletionSource<bool>();
            s.StartupDelay = (ms,token) => { due = ms; return delay.Task; };
            s.CheckRelease = delegate { Interlocked.Increment(ref checks); return null; };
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
            Pump(() => due != 0);
            Check(due == 30000 && Volatile.Read(ref checks) == 0,"Tray launch waits 30 seconds before checking");
            delay.SetResult(true);
            Pump(() => Volatile.Read(ref checks) == 1);
            Check(!w.IsVisible,"Startup update check keeps tray launch hidden");
            s.Restore();
            Check(w.IsVisible,"Open a background instance");
            SizeWindow(s,handle);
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
            Check(Volatile.Read(ref checks)==1,"Tray restores do not repeat the startup check");
            w.Close();
            RememberSize(folder);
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
