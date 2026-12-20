using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JohnClipper;

internal static class UiProbe
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Click(Window w, string key)
    {
        var b = (Button)w.FindName(key);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void Snap(Window window, string file)
    {
        var ui = (FrameworkElement)window.Content;
        ui.Measure(new Size(676,756));
        ui.Arrange(new Rect(0,0,676,756));
        ui.UpdateLayout();
        var bitmap = new RenderTargetBitmap(676,756,96,96,PixelFormats.Pbgra32);
        bitmap.Render(ui);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var f = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file+".png"))) encoder.Save(f);
    }

    [STAThread]
    static int Main()
    {
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string folder = Path.Combine(home, "UiTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var config = new Settings { Folder = folder };
            var shell = new Shell(config,true);
            var window = shell.Window;
            Snap(window,"empty");
            Click(window,"Plus");
            Check(config.Seconds == 16,"Increase duration");
            Click(window,"Minus");
            Check(config.Seconds == 15,"Decrease duration");
            Click(window,"Hotkey");
            shell.Assign(0x78);
            Check(config.Hotkey == 0x78,"Change global key");
            Click(window,"Hold");
            Check(config.Mode == 2,"Select PTT");
            Click(window,"Talk");
            shell.Assign(5);
            Check(config.TalkKey == 5,"Bind side mouse button");
            Click(window,"Open");
            Check(config.Mode == 1,"Select open microphone");
            Click(window,"Off");
            Check(config.Mode == 0,"Disable microphone");
            Click(window,"Split");
            Check(!shell.Audio.Separate,"Disable app tracks");
            Click(window,"Split");
            Check(shell.Audio.Separate,"Enable app tracks");
            long now = History.Now;
            var track = new Channel(-2,"PC audio",null,15,null);
            var data = new short[44100 * 24];
            for (int i=0; i<data.Length; i++)
                data[i] = (short)(Math.Sin(i*.024) * 16500 * Math.Sin(i * .00002) * (.6+.4*Math.Cos(i*.000075)));
            long start = now - data.Length / 2;
            var replay = new History(15,start);
            typeof(Channel).GetField("Buffer").SetValue(track,replay);
            replay.Append((long)(start*10000000.0/44100),data,data.Length/2);
            track.Ready = true;
            shell.Audio.Pc = track;
            shell.Audio.Since = start;
            shell.Audio.Paused = false;
            Click(window,"Plus");
            Click(window,"Minus");
            Click(window,"Save");
            var frame = new DispatcherFrame();
            int ticks = 0;
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            tick.Tick += delegate
            {
                if (++ticks > 150 || Directory.Exists(folder) && Directory.GetFiles(folder, "*.mp3", SearchOption.AllDirectories)
                    .Any(p => Path.GetFileName(p) == "PC audio.mp3")) frame.Continue = false;
            };
            tick.Start();
            Dispatcher.PushFrame(frame);
            tick.Stop();
            var clip = Clip.Recent(folder).Single();
            Check(File.Exists(clip.MainMp3),"Save and list a complete clip");
            ((Border)window.FindName("Notice")).Visibility = Visibility.Collapsed;
            Snap(window,"home");
            shell.Edit(clip);
            Snap(window,"editor");
            Check(((StackPanel)window.FindName("Home")).Visibility == Visibility.Collapsed,"Switch to editor");
            Click(window,"Pause");
            Check(shell.Audio.Paused && shell.Audio.Pc == null,"Pause discards replay");
            window.Close();
            application.Shutdown();
            Console.WriteLine("UI controls, synthetic save, library, editor and pause passed.");
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(folder) && Path.GetDirectoryName(folder) == home.TrimEnd('\\') &&
                Path.GetFileName(folder).StartsWith("UiTest-",StringComparison.Ordinal))
                Directory.Delete(folder,true);
        }
    }
}
