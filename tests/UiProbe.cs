using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JohnBeClippin;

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

    static Channel Source(string name, int pid, long start, short[] samples)
    {
        var channel = new Channel(pid,name,null,15,null);
        var replay = new History(15,start);
        typeof(Channel).GetField("Buffer").SetValue(channel,replay);
        replay.Append((long)(start*10000000.0/44100),samples,samples.Length/2);
        channel.Ready = true;
        return channel;
    }

    static void Snap(Window window, string file)
    {
        var ui = (FrameworkElement)window.Content;
        ui.Measure(new Size(676,820));
        ui.Arrange(new Rect(0,0,676,820));
        ui.UpdateLayout();
        var bitmap = new RenderTargetBitmap(676,820,96,96,PixelFormats.Pbgra32);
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
            var config = Settings.Load(folder,folder);
            config.Folder = folder;
            var shell = new Shell(config,true);
            var window = shell.Window;
            Snap(window,"empty");
            Check(config.StartWithWindows,"Startup enabled by default");
            Check(config.Hotkey == 0x24 && ((Button)window.FindName("Hotkey")).Content.ToString() == "Home",
                "New users save with Home");
            Click(window,"Preferences");
            ((TextBlock)window.FindName("SavePath")).Text = @"Music\JohnBeClippin";
            Snap(window,"settings");
            Click(window,"Startup");
            Check(!Settings.Load(folder,folder).StartWithWindows,"Remember startup disabled");
            Click(window,"Startup");
            Check(Settings.Load(folder,folder).StartWithWindows,"Remember startup enabled");
            Click(window,"Done");
            Click(window,"Plus");
            Check(config.Seconds == 20 && Settings.Load(folder,folder).Seconds == 20,"Increase duration by five");
            Click(window,"Minus");
            Check(config.Seconds == 15,"Decrease duration by five");
            for (int n=0;n<4;n++) Click(window,"Minus");
            Check(config.Seconds == 5,"Last full five-second step");
            for (int n=0;n<26;n++) Click(window,"Plus");
            Check(config.Seconds == 120,"Upper duration limit");
            for (int n=0;n<21;n++) Click(window,"Minus");
            Click(window,"Hotkey");
            shell.Assign(0x78);
            Check(config.Hotkey == 0x78,"Change global key");
            Click(window,"Hotkey");
            shell.Assign(0x77);
            Click(window,"Hold");
            Check(config.Mode == 2,"Select PTT");
            Click(window,"Talk");
            shell.Assign(5, true);
            Check(!shell.TalkHeld(k => k == 5) && !shell.TalkHeld(k => false) && shell.TalkHeld(k => k == 5),
                "Assignment is silent until the next press");
            Check(config.TalkKey == 5,"Bind side mouse button");
            var persisted = Settings.Load(folder,folder);
            Check(persisted.Hotkey == 0x77 && persisted.Mode == 2 && persisted.TalkKey == 5,
                "Remember microphone and hotkeys");
            Check(!shell.TalkHeld(k => false), "Gate closed at rest");
            shell.SetDetectedDiscord(6);
            Check(shell.TalkHeld(k => k == 6) && shell.TalkHeld(k => k == 5), "Either assigned button opens the mic");
            Check(shell.TalkHeld(k => true) && shell.TalkHeld(k => k == 5) && !shell.TalkHeld(k => false),
                "Keep capturing until both buttons are released");
            shell.SetDetectedDiscord(config.Hotkey);
            Check(!shell.TalkHeld(k => k == config.Hotkey) && shell.TalkHeld(k => k == 5),
                "Conflicting Discord shortcut stays inactive without breaking the game");
            shell.SetDetectedDiscord(0x56);
            Click(window,"Hotkey");
            shell.Assign(0x56);
            Check(config.Hotkey == 0x77 && !shell.TalkHeld(k => true), "Reject saving with Discord key and mute during binding");
            shell.Assign(0x24);
            Click(window,"DiscordTalk");
            shell.Assign(0x24);
            Check(config.DiscordAuto, "Reject Discord key equal to save hotkey");
            shell.Assign(512 | 4);
            shell.SetDetectedDiscord(6);
            persisted = Settings.Load(folder,folder);
            Check(!persisted.DiscordAuto && persisted.DiscordKey == (512 | 4) && persisted.TalkKey == 5 &&
                  !shell.TalkHeld(k => k == 6) && shell.TalkHeld(k => k == (512 | 4)), "Manual override wins and persists");
            Click(window,"ClearGame");
            Check(!shell.TalkHeld(k => k == 5) && shell.TalkHeld(k => k == (512 | 4)), "Clear just the game slot");
            Click(window,"ClearDiscord");
            Check(!shell.TalkHeld(k => true), "Both slots cleared");
            Click(window,"DiscordAuto");
            shell.SetDetectedDiscord(5);
            Check(shell.TalkHeld(k => k == 5) && Settings.Load(folder,folder).DiscordAuto, "Resume following Discord");
            shell.SetDetectedDiscord(0);
            Check(!shell.TalkHeld(k => true), "Lost auto binding cannot leave a stale key");
            Click(window,"Open");
            Check(config.Mode == 1,"Select open microphone");
            Click(window,"Off");
            Check(config.Mode == 0,"Disable microphone");
            Click(window,"Split");
            Check(!shell.Audio.Separate && !Settings.Load(folder,folder).Separate,"Disable and persist app tracks");
            Click(window,"Split");
            Check(shell.Audio.Separate,"Enable app tracks");
            Click(window,"Hold");
            Click(window,"Talk");
            shell.Assign(0x56);
            shell.SetDetectedDiscord(5);
            var speech = new short[44100 * 24];
            var game = new short[speech.Length];
            var voice = new short[speech.Length];
            for (int i=0; i<speech.Length; i++)
            {
                double t = i/88200.0;
                speech[i] = (short)(Math.Sin(i*.024) * 18500 * Math.Max(0,Math.Sin(2.1*t)) * (.56+.44*Math.Cos(17*t)));
                game[i] = (short)(Math.Cos(i*.063)* (1100 + 7500*Math.Pow(Math.Abs(Math.Sin(1.5*t)),12)));
                voice[i] = (short)(Math.Sin(i*.039)*14000*Math.Max(0,-Math.Sin(2.1*t)) * (.64+.36*Math.Cos(13*t)));
            }
            var data = Clips.Mix(new[] { speech, game });
            long start = History.Now - data.Length / 2;
            var sources = (Dictionary<int,Channel>)typeof(Recorder).GetField("apps",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(shell.Audio);
            sources[1] = Source("Discord",1,start,speech);
            sources[2] = Source("Game",2,start,game);
            shell.Audio.Pc = Source("PC audio",-2,start,data);
            shell.Audio.Mic = Source("Microphone",-1,start,voice);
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
                if (++ticks > 200 || ((StackPanel)window.FindName("Library")).Children.OfType<DockPanel>().Any())
                    frame.Continue = false;
            };
            tick.Start();
            Dispatcher.PushFrame(frame);
            tick.Stop();
            var clip = Clip.Recent(folder).Single();
            Check(clip.Tracks.Length == 5 && File.Exists(clip.MainMp3),"Save and list a complete clip");
            ((Border)window.FindName("Notice")).Visibility = Visibility.Collapsed;
            Snap(window,"home");
            var list = (StackPanel)window.FindName("Library");
            var row = list.Children.OfType<DockPanel>().Single();
            var trash = row.Children.OfType<Button>().Single(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "DeleteClip");
            trash.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Grid)window.FindName("DeletePanel")).Visibility == Visibility.Visible,"Show delete confirmation");
            Snap(window,"delete");
            Click(window,"CancelDelete");
            Check(Clip.Recent(folder).Length == 1 && File.Exists(clip.MainMp3),"Cancel preserves the clip");
            shell.Edit(clip);
            Check(((StackPanel)window.FindName("Home")).Visibility == Visibility.Collapsed,"Switch to editor");
            var editor = (StackPanel)window.FindName("Editor");
            var lanes = Enumerable.Range(0,5).Select(i => (Wave)editor.FindName("Wave"+i)).ToArray();
            ticks = 0;
            var loaded = new DispatcherFrame();
            var loading = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            loading.Tick += delegate { if (lanes.All(l => l.HasPeaks) || ++ticks > 250) loaded.Continue=false; };
            loading.Start();
            Dispatcher.PushFrame(loaded);
            loading.Stop();
            Check(lanes.All(l=>l.HasPeaks),"All tracks loaded");
            int begin = lanes[0].Start;
            ((Button)editor.FindName("Track2")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(lanes[2].IsSelected && !lanes[0].IsSelected && lanes[2].Start == begin,"Select app without losing range");
            Snap(window,"editor");
            var duration = (Slider)editor.FindName("Duration");
            duration.Value = 1.75;
            Check(lanes.All(w => w.Start == begin && w.End - w.Start == 77175),"Shared fine-grained trim");
            var export = (Button)editor.FindName("Export");
            export.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ticks = 0;
            var wait = new DispatcherFrame();
            var progress = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            progress.Tick += delegate { if (export.IsEnabled || ++ticks > 100) wait.Continue=false; };
            progress.Start();
            Dispatcher.PushFrame(wait);
            progress.Stop();
            var cut = new FileInfo(Directory.GetFiles(clip.Folder,"App - Discord - cut *.mp3").Single());
            Check(cut.Length > 34000 && cut.Length < 39000, "Export trimmed application MP3");
            Click(window,"Pause");
            Check(shell.Audio.Paused && shell.Audio.Pc == null,"Pause discards replay");
            Check(!shell.TalkHeld(k => k == 5), "Pause clears the last imported Discord shortcut");
            Check(Settings.Load(folder,folder).Paused,"Pause persists");
            ((TextBox)window.FindName("Seconds")).Text = "43";
            window.Close();
            Check(Settings.Load(folder,folder).Seconds == 43,"Save typed duration on close");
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
