using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    static void Until(Func<bool> ok, string message)
    {
        var frame = new DispatcherFrame();
        int n = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += delegate { if (ok() || ++n > 500) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(ok(),message);
    }

    // Hold a synthetic device open at a known sample position. Comparing the
    // actual PCM catches a player that moves the cursor but plays the wrong cut.
    sealed class Device
    {
        public short[] Heard;
        public volatile Action<int> Advance;
        public volatile bool Finish, Stopped;

        public void Run(Stream input, int frames, Action<int> report, System.Threading.CancellationToken cancel)
        {
            try
            {
                var bytes = new byte[frames * 4];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int got = input.Read(bytes,offset,Math.Min(1373,bytes.Length-offset));
                    Check(got > 0,"PCM streaming ended early");
                    offset += got;
                }
                Heard = new short[frames * 2];
                Buffer.BlockCopy(bytes,0,Heard,0,bytes.Length);
                report(0);
                Advance = report;
                for (int i = 0; i < 2000 && !Finish; i++) if (cancel.WaitHandle.WaitOne(5)) return;
                report(frames);
            }
            finally { Stopped = true; }
        }
    }

    static Device Start(Shell shell, Button button, short[] expected)
    {
        var output = new Device();
        shell.PlaybackOutput = output.Run;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Until(() => output.Advance != null,"Device started");
        Check(output.Heard.SequenceEqual(expected),"Play or Preview received incorrect PCM");
        return output;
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

    static void Snap(Window window, string file, int width = 676, int height = 820)
    {
        var ui = (FrameworkElement)window.Content;
        ui.Measure(new Size(width,height));
        ui.Arrange(new Rect(0,0,width,height));
        ui.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(ui);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var f = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file+".png"))) encoder.Save(f);
    }

    // Two unequal imports share a 36 second timeline. Exercise the real
    // render callback without moving the user's mouse or opening a window.
    static void DragSelection(Window window, Wave wave, Wave other, Wave detail)
    {
        var ui = (FrameworkElement)window.Content;
        ui.Measure(new Size(676,820));
        ui.Arrange(new Rect(0,0,676,820));
        ui.UpdateLayout();
        const int rate = History.Rate;
        double px = wave.ActualWidth/36;
        int edits = 0;
        wave.Edited += () => edits++;
        Check(px > 0 && wave.Start == 0 && wave.End == Clips.Limit,"Drag fixture initialized");
        wave.BeginDrag(2*px);
        for (int i = 1; i <= 1000; i++) wave.QueueDrag((2 + i/50.0)*px);
        Check(edits == 0,"Mouse moves should wait for the render pass");
        Until(() => edits != 0,"Render the latest pointer position");
        Check(edits == 1 && wave.Start == 20*rate && other.Start == wave.Start &&
            other.End == wave.End && detail.End - detail.Start == Clips.Limit,
            "Coalesce 1,000 events and synchronize the entire timeline");
        wave.QueueDrag(30*px);
        wave.EndDrag(14.02*px);
        Check(edits == 2 && wave.Start == 1202*441 && other.End == 2202*441,
            "Release wins over a queued move with sample precision");
        double grab = 12.02*px - 4;
        wave.BeginDrag(grab);
        wave.EndDrag(grab + px);
        Check(wave.Start == 1302*441 && wave.End == 2202*441,"Left handle keeps its grab offset");
        grab = 22.02*px + 4;
        wave.BeginDrag(grab);
        wave.EndDrag(grab - px);
        Check(wave.Start == 1302*441 && wave.End == 2102*441,"Right handle keeps its grab offset");
        wave.BeginDrag(13.02*px - 4);
        wave.EndDrag(-15);
        Check(wave.Start == 0 && wave.End == Clips.Limit,"Slide the left handle beyond the timeline");
        wave.BeginDrag(10*px + 4);
        wave.EndDrag(36*px + 15);
        Check(wave.End == 36*rate && wave.Start == wave.End - Clips.Limit,
            "Slide the right handle beyond the timeline");
        wave.BeginDrag(34*px);
        wave.QueueDrag(10*px);
        wave.CancelDrag();
        int count = edits;
        detail.BeginDrag(detail.ActualWidth*10/12);
        detail.QueueDrag(detail.ActualWidth*9/12);
        Until(() => other.End == 35*rate,"Fine trim moves both lanes");
        detail.EndDrag(detail.ActualWidth*9/12);
        Check(edits == count && wave.End == other.End && wave.Start == other.Start,
            "Cancelled drag cannot overwrite the next edit");
        wave.BeginDrag(8*px);
        Check(wave.Start == 8*rate-Clips.Limit/2,"Click outside the selection centers the cut");
        wave.EndDrag(8*px);
        Check(edits == count+1,"Stationary release does not reapply the same edit");
        wave.BeginDrag(8*px);
        wave.QueueDrag(30*px); // The next open must discard this pending edit.
    }

    // The first and last seconds contain a loud transient. The cut between
    // them is quiet. A second, inverted lane cancels it sample for sample.
    static void Volume(Shell shell, StackPanel editor, string folder)
    {
        const int rate = History.Rate;
        var dir = Directory.CreateDirectory(Path.Combine(folder,"Gain")).FullName;
        var quiet = new short[8*rate];
        for (int i=0; i<quiet.Length/2; i++)
        {
            double tone = Math.Sin(2*Math.PI*i*440/rate);
            int amplitude = i < rate || i >= 3*rate ? 31000 : 1700;
            quiet[2*i] = (short)(tone*amplitude);
            quiet[2*i+1] = (short)(tone*amplitude*.6);
        }
        var paths = new[] { Path.Combine(dir,"App - Discord.wav"), Path.Combine(dir,"Microphone.wav") };
        Clips.WriteWave(paths[0],quiet);
        Clips.WriteWave(paths[1],quiet.Select(x => (short)-x).ToArray());
        var clip = new Clip { Folder=dir, Tracks=paths, Requested=paths[0] };
        shell.Edit(clip);
        var wave = (Wave)editor.FindName("Wave0");
        var gain = (Slider)editor.FindName("ClipGain");
        var auto = (Button)editor.FindName("AutoGain");
        var reset = (Button)editor.FindName("ResetGain");
        var save = (Button)editor.FindName("Export");
        var toggle = (Button)editor.FindName("Track1");
        Action<Button> press = b => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Until(() => wave.HasPeaks,"Open quiet audio");
        Check(gain.IsEnabled && gain.Value == 0 && !reset.IsEnabled,"Default volume is neutral");
        wave.Start = rate;
        wave.End = 3*rate;
        wave.Edited();
        press(auto);
        Until(() => auto.IsEnabled,"Measure quiet selection");
        Check(gain.Value == 24 && reset.IsEnabled,"Auto should ignore unrelated loud peaks");
        var sample = Clips.Selection(quiet,rate,2*rate);
        ClipGain.Apply(sample,24);
        var preview = (Button)editor.FindName("Preview");
        var device = Start(shell,preview,sample);
        gain.Value=12;
        device.Advance(rate);
        Until(() => !device.Stopped && wave.Playhead==2*rate,"Volume adjustment keeps playback running");
        press(preview);
        Until(() => device.Stopped,"Stop adjusted preview");
        var full = (short[])quiet.Clone();
        ClipGain.Apply(full,12);
        var play = (Button)editor.FindName("Play");
        var playing = Start(shell,play,full);
        press(play);
        Until(() => playing.Stopped,"Stop adjusted full playback");
        Snap(shell.Window,"volume");
        press(save);
        gain.Value=-24;
        Until(() => save.IsEnabled,"Write boosted MP3");
        var path = Directory.GetFiles(dir,"*.mp3").Single();
        double actual = MeasureTone(path);
        Check(Math.Abs(actual-12)<1.2,"MP3 must use the gain at the time of export");
        Check(Clips.ReadWave(paths[0]).SequenceEqual(quiet),"Boost changed the original");
        press(reset);
        Check(gain.Value==0 && !reset.IsEnabled,"Reset to original volume");
        press(toggle);
        press(auto);
        Until(() => auto.IsEnabled,"Analyze phase cancellation");
        Check(gain.Value==0 && ((TextBlock)shell.Window.FindName("Message")).Text.Contains("No sound"),
            "Never boost a canceled mix");
        press(toggle);
        press(auto);
        gain.Value=7;
        Until(() => auto.IsEnabled,"Manual gain supersedes pending Auto");
        Check(gain.Value==7,"An older analysis replaced the manual volume setting");
        press(auto);
        shell.Edit(clip);
        var next=(Slider)editor.FindName("ClipGain");
        Until(() => next.IsEnabled,"Reopen after Auto");
        Check(next.Value==0,"Volume from another edit leaked into the new clip");
        Console.WriteLine("Volume passed cancellation, fresh clips, Auto, boosted playback and MP3 round trip (+12 dB requested, {0:+0.00} dB measured).",actual);
        Balance(shell,editor,clip);
    }

    // Measure the middle second, away from the MP3 encoder padding and fades.
    static double MeasureTone(string path)
    {
        const int rate = History.Rate;
        var decoded = AudioFile.Decode(path,3*rate,false,System.Threading.CancellationToken.None);
        double energy = 0;
        for (int i=rate/2; i<rate+rate/2; ++i)
            energy += (double)decoded[i*2]*decoded[i*2];
        return 20*Math.Log10(Math.Sqrt(energy/rate)*Math.Sqrt(2)/1700);
    }

    static void Balance(Shell shell, StackPanel editor, Clip clip)
    {
        const int rate = History.Rate;
        var wave = (Wave)editor.FindName("Wave0");
        var discord = (Slider)editor.FindName("TrackGain0");
        var mic = (Slider)editor.FindName("TrackGain1");
        var master = (Slider)editor.FindName("ClipGain");
        var auto = (Button)editor.FindName("AutoGain");
        var save = (Button)editor.FindName("Export");
        Action<string> press = key => ((Button)editor.FindName(key)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        wave.Start = rate;
        wave.End = 3*rate;
        wave.Edited();
        press("Track1");
        Check(discord.IsEnabled && mic.IsEnabled && discord.Value==0 && mic.Value==0,"Independent neutral controls");
        discord.Value=6;
        mic.Value=-6;
        press("Solo0");
        press("Track1");
        Check(discord.Value==6 && mic.Value==-6 && master.Value==0,"Solo and mute must remember each level");
        Snap(shell.Window,"balance");

        // The inverted tone now partially cancels the boosted one. Measuring
        // before the track controls would see silence instead of a 21 dB boost.
        press("AutoGain");
        Until(() => auto.IsEnabled,"Measure balanced selection");
        Check(master.Value==21,"Auto must measure the adjusted mix");
        press("ResetGain");
        Check(master.Value==0 && discord.Value==6 && mic.Value==-6,"Master reset changed the balance");
        master.Value=3;
        var tracks = clip.Tracks.Select(f => new TrackOverview(f,System.Threading.CancellationToken.None)).ToArray();
        var full = TrackMix.Cut(tracks,0,4*rate,new[] { 6,-6 });
        var cut = Clips.Selection(full,rate,2*rate);
        ClipGain.Apply(full,3);
        ClipGain.Apply(cut,3);
        var device = Start(shell,(Button)editor.FindName("Play"),full);
        press("Play");
        Until(() => device.Stopped,"Stop balanced full playback");
        device = Start(shell,(Button)editor.FindName("Preview"),cut);
        press("Preview");
        Until(() => device.Stopped,"Stop balanced preview");

        press("Export");
        press("TrackReset0");
        Check(discord.Value==0 && mic.Value==-6 && master.Value==3,"Reset affected another level");
        press("TrackReset1");
        Check(mic.Value==0,"Reset the microphone");
        master.Value=0;
        Until(() => save.IsEnabled,"Export balanced MP3");
        double actual = MeasureTone(Directory.GetFiles(clip.Folder,"Mix - cut *.mp3").Single());
        double expected = 3 + 20*Math.Log10(Math.Pow(10,.3)-Math.Pow(10,-.3));
        Check(Math.Abs(actual-expected)<.8,"MP3 should use both track levels and master from the export click");

        discord.Value=6;
        mic.Value=-6;
        press("AutoGain");
        mic.Value=-12;
        Until(() => auto.IsEnabled,"Track edit supersedes pending Auto");
        Check(master.Value==0,"Old analysis replaced the master after a track edit");
        shell.Edit(clip);
        Until(() => ((Wave)editor.FindName("Wave0")).HasPeaks,"Reopen after balancing");
        Check(((Slider)editor.FindName("TrackGain0")).Value==0 && ((Slider)editor.FindName("TrackGain1")).Value==0,
            "Track levels leaked into another session");
        Console.WriteLine("Balance passed Solo, reset, Auto, fresh clips, Play, Preview and MP3 ({0:+0.00} dB expected, {1:+0.00} dB measured).",expected,actual);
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
            var recentCount = (TextBlock)window.FindName("RecentClipCount");
            Check(recentCount.Text == "0" && recentCount.ActualWidth > 0,"Empty library shows a zero count");
            var header = (Grid)window.FindName("Header");
            var title = (TextBlock)window.FindName("AppName");
            var version = (TextBlock)window.FindName("AppVersion");
            var logo = (Image)window.FindName("BrandIcon");
            var folderButton = (Button)window.FindName("Folder");
            var preferences = (Button)window.FindName("Preferences");
            Func<FrameworkElement,double> left = item => item.TranslatePoint(new Point(0,0),header).X;
            Func<FrameworkElement,double> right = item => left(item) + item.ActualWidth;
            Check(title.Text == "JohnBeClippin" && Math.Abs(left(title)+title.ActualWidth/2-header.ActualWidth/2) <= 1,
                "Center the name independently of the icon, buttons and version");
            Check(version.Text == "v" + typeof(Shell).Assembly.GetName().Version.ToString(3) &&
                left(version)-right(title) >= 5 && left(version)-right(title) <= 12,
                "Display the assembly version immediately after the name");
            Check(right(folderButton) < left(logo) && right(logo) < left(title) && right(version) < left(preferences),
                "Keep header artwork and controls separated");
            Check(config.StartWithWindows,"Startup enabled by default");
            Check(config.Hotkey == 0x24 && ((Button)window.FindName("Hotkey")).Content.ToString() == "Home",
                "New users save with Home");
            Click(window,"Preferences");
            ((TextBlock)window.FindName("SavePath")).Text = @"Music\JohnBeClippin";
            Snap(window,"settings");
            var optionsStatus = (TextBlock)window.FindName("OptionsStatus");
            Check(optionsStatus.Visibility == Visibility.Collapsed && optionsStatus.Text == "",
                "Settings should end at the update switch when there is no error");
            foreach (string name in new[] { "Startup", "AutoUpdates", "ToneVolume", "CheckUpdates" })
            {
                var control = (Control)window.FindName(name);
                Check(control.FocusVisualStyle == window.FindResource("KeyboardFocus") &&
                    !control.Template.Triggers.OfType<Trigger>().Any(t => t.Property == UIElement.IsKeyboardFocusedProperty),
                    name + " should leave focus cues to keyboard navigation");
            }
            var checkUpdates = (Button)window.FindName("CheckUpdates");
            var updateStatus = (TextBlock)window.FindName("UpdateStatus");
            Check(((TextBlock)window.FindName("UpdateVersion")).Text.EndsWith(version.Text) &&
                checkUpdates.ActualWidth >= 140,"Current client version and update action in Settings");
            Func<bool> updateIdle = () => (string)checkUpdates.Content == "Check for updates";
            shell.CheckRelease = (current,cancel) => {
                Check(current == typeof(Shell).Assembly.GetName().Version,"Check the installed version");
                return null;
            };
            Click(window,"CheckUpdates");
            Until(updateIdle,"Update check finished");
            Check(updateStatus.Text.Contains("up to date"),"Show no newer release");
            shell.CheckRelease = delegate { throw new System.Net.WebException("offline"); };
            Click(window,"CheckUpdates");
            Until(updateIdle,"Network error releases the button");
            Check(updateStatus.Text.Contains("GitHub") && window.IsEnabled,"Offline check allows retry");
            shell.CheckRelease = (current,cancel) => {
                if (!cancel.WaitHandle.WaitOne(3000)) throw new Exception("Missing cancellation");
                cancel.ThrowIfCancellationRequested();
                return null;
            };
            Click(window,"CheckUpdates");
            Check((string)checkUpdates.Content == "Cancel","The check is cancelable");
            Click(window,"CheckUpdates");
            Until(updateIdle,"Cancel a running update check");
            Check(updateStatus.Text.Contains("canceled"),"Cancellation is visible");
            Click(window,"CheckUpdates");
            Click(window,"Done");
            Until(updateIdle,"Closing Settings cancels a pending check");
            Check(updateStatus.Text.Contains("canceled"),"No restart after closing settings");
            Click(window,"Preferences");
            shell.CheckRelease = null;
            Click(window,"License");
            var license = (TextBox)window.FindName("LicenseText");
            Check(license.Visibility == Visibility.Visible && license.Text.Contains("END OF TERMS AND CONDITIONS")
                && license.Text.Contains("github.com/Kesslur/JohnBeClippin"),"GPLv3 and source location included");
            Click(window,"License");
            Check(license.Visibility == Visibility.Collapsed,"Return to settings");
            int sounds = 0;
            short[] heard = null;
            shell.SoundOutput = (samples, token) => { heard = samples; System.Threading.Interlocked.Increment(ref sounds); };
            var tonePreview = (Button)window.FindName("TonePreview");
            Check(config.SaveSound == "Prism" && config.SoundVolume == 70,"Default saved sound and volume");
            ((Slider)window.FindName("ToneVolume")).Value = 40;
            shell.SetTone("Arcade");
            Click(window,"TonePreview");
            Until(() => tonePreview.IsEnabled && sounds == 1,"Preview selected sound");
            Check(ClipSound.Make(1).Select(v => (short)(v * 40 / 100)).SequenceEqual(heard), "Apply volume without changing Windows volume");
            int interrupted = 0;
            var realSink = shell.SoundOutput;
            shell.SoundOutput = (samples, token) =>
            {
                System.Threading.Interlocked.Increment(ref interrupted);
                if (token.WaitHandle.WaitOne(2000)) System.Threading.Interlocked.Increment(ref interrupted);
            };
            Click(window,"TonePreview");
            Until(() => interrupted == 1, "Preview reached the output");
            shell.SetTone("Off");
            Until(() => interrupted == 2, "Mute immediately stops an active cue");
            shell.SoundOutput = realSink;
            Check(!tonePreview.IsEnabled && Settings.Load(folder,folder).SaveSound == "Off", "Mute persists");
            shell.SetTone("Prism");
            Check(Settings.Load(folder,folder).SoundVolume == 40, "Sound level persists");
            Click(window,"Startup");
            Check(!Settings.Load(folder,folder).StartWithWindows,"Remember startup disabled");
            string settingsFile = config.StoragePath;
            // Force a save error by treating the test profile file as a directory.
            config.StoragePath = Path.Combine(settingsFile,"unwritable.xml");
            Click(window,"Startup");
            Check(optionsStatus.Visibility == Visibility.Visible && optionsStatus.Text.Contains("Could not change startup"),
                "Settings must still report a failed save");
            config.StoragePath = settingsFile;
            Click(window,"Startup");
            Check(Settings.Load(folder,folder).StartWithWindows,"Remember startup enabled");
            Check(optionsStatus.Visibility == Visibility.Collapsed,"Successful retry clears the error row");
            Click(window,"Done");
            Click(window,"Plus");
            Check(config.Seconds == 20 && Settings.Load(folder,folder).Seconds == 20,"Increase duration by five");
            Click(window,"Minus");
            Check(config.Seconds == 15,"Decrease duration by five");
            for (int n=0;n<4;n++) Click(window,"Minus");
            Check(config.Seconds == 5,"Last full five-second step");
            var seconds = (TextBox)window.FindName("Seconds");
            var plus = (Button)window.FindName("Plus");
            for (int n=5; n<120; n+=5) Click(window,"Plus");
            Check(config.Seconds == 120 && plus.IsEnabled && Settings.Load(folder,folder).Seconds == 120,
                "Former two-minute maximum remains valid and can increase");
            for (int n=120; n<295; n+=5) Click(window,"Plus");
            Check(config.Seconds == 295 && plus.IsEnabled,"Enable the final five-second step");
            Click(window,"Plus");
            Check(config.Seconds == 300 && shell.Audio.Seconds == 300 && seconds.Text == "300" &&
                !plus.IsEnabled && Settings.Load(folder,folder).Seconds == 300,"Five-minute recorder and saved setting");
            Click(window,"Minus");
            Check(config.Seconds == 295 && plus.IsEnabled,"Step down from five minutes");
            Action<string> typeSeconds = value =>
            {
                seconds.Text = value;
                seconds.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,seconds,plus)
                    { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            };
            typeSeconds("301");
            Check(config.Seconds == 295 && seconds.Text == "295" && Settings.Load(folder,folder).Seconds == 295,
                "Reject out-of-range duration without losing the saved setting");
            typeSeconds("300");
            Check(config.Seconds == 300 && !plus.IsEnabled,"Accept typed five-minute duration");
            typeSeconds("15");
            Check(config.Seconds == 15 && plus.IsEnabled,"Return to the default replay duration");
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
            // Keep the fixture aligned to the recorder's 10 ms silence bins.
            // A random phase can isolate +/-1 or 2 samples that it discards as dither.
            start -= start % (History.Rate / 100);
            var sources = (Dictionary<int,Channel>)typeof(Recorder).GetField("apps",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(shell.Audio);
            sources[1] = Source("Discord",1,start,speech);
            sources[2] = Source("Game",2,start,game);
            shell.Audio.Pc = Source("PC audio",-2,start,data);
            // Discord's Phoenix mouse3 is Windows Mouse 4. Deliver synthetic
            // audio after release, with unwanted signal on both sides of the hold.
            var microphone = shell.Audio.Mic = new Channel(-1,"Microphone",null,15,
                () => shell.TalkHeld(k => false),new History(15,start)) { Ready=true };
            int side = DiscordShortcut.Parse(new[] { "mouse3" });
            shell.SetDetectedDiscord(side);
            // Reproduce a real Discord hold: raw button events arrive while
            // GetAsyncKeyState returns false for every microphone packet.
            shell.mouseTalk.Apply(new IntPtr(42),0x40);
            microphone.ObserveGate(shell.TalkHeld(k => false),start + 441);
            shell.mouseTalk.Apply(new IntPtr(42),0x80);
            microphone.ObserveGate(shell.TalkHeld(k => false),start + voice.Length/2 - 441);
            var noisy = (short[])voice.Clone();
            for (int i=0; i<882; ++i)
            {
                voice[i] = voice[voice.Length-1-i] = 0;
                noisy[i] = noisy[noisy.Length-1-i] = 27000;
            }
            microphone.Accept((long)Math.Round(start * 10000000.0 / History.Rate),noisy,noisy.Length/2);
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
            var savedMic = Clips.ReadWave(Path.Combine(clip.Folder,"Tracks","Microphone.wav"));
            Check(savedMic.Take(voice.Length).SequenceEqual(voice) && savedMic.Skip(voice.Length).All(x => x == 0),
                "Discord Mouse 4 preserves held voice samples in an independent WAV and excludes unheld noise");
            Check(((TextBlock)window.FindName("MicStatus")).Text == "Mic in replay","Confirm voice remains in the buffer");
            Until(() => sounds == 2 && tonePreview.IsEnabled,"Notify after a successful save");
            Check(heard.Length == ClipSound.Make(0).Length,"Preview and save use the correct sound");
            ((Border)window.FindName("Notice")).Visibility = Visibility.Collapsed;
            Snap(window,"home");
            Check(recentCount.Text == "1","Count one clip across multiple tracks and exports");
            Click(window,"ToggleGame");
            Snap(window,"discord-only");
            Click(window,"ToggleGame");
            var list = (StackPanel)window.FindName("Library");
            var row = list.Children.OfType<DockPanel>().Single();
            var libraryButton = row.Children.OfType<Button>().Single(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "PlayClip");
            var libraryOutput = Start(shell,libraryButton,Clips.ReadWave(clip.Tracks[0]));
            libraryOutput.Advance(5*History.Rate);
            var bar = row.Children.OfType<StackPanel>().Single().Children.OfType<DockPanel>().Single()
                .Children.OfType<ProgressBar>().Single();
            Until(() => bar.Value > .3 && bar.Value < .5,"Move the library position line");
            Snap(window,"library-play");
            libraryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => libraryOutput.Stopped,"Stop library playback");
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
            var lanes = Enumerable.Range(0,4).Select(i => (Wave)editor.FindName("Wave"+i)).ToArray();
            ticks = 0;
            var loaded = new DispatcherFrame();
            var loading = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            loading.Tick += delegate { if (lanes.All(l => l.HasPeaks) || ++ticks > 250) loaded.Continue=false; };
            loading.Start();
            Dispatcher.PushFrame(loaded);
            loading.Stop();
            Check(lanes.All(l=>l.HasPeaks),"All tracks loaded");
            int begin = lanes[0].Start;
            var switches = Enumerable.Range(0,4).Select(i => (Button)editor.FindName("Track"+i)).ToArray();
            Action<int> toggle = i => switches[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(lanes[0].IsSelected && lanes[1].IsSelected && !lanes[2].IsSelected && !lanes[3].IsSelected,
                "Select PC and You by default without doubling applications");
            toggle(2);
            Check(!lanes[0].IsSelected && lanes[1].IsSelected && lanes[2].IsSelected,
                "Selecting Discord keeps the microphone and replaces PC");
            toggle(3);
            Check(lanes.Skip(1).All(l => l.IsSelected),"Include both applications plus voice");
            toggle(0);
            Check(lanes[0].IsSelected && lanes[1].IsSelected && !lanes[2].IsSelected && !lanes[3].IsSelected,
                "Selecting PC removes its constituent applications");
            toggle(0);
            toggle(1);
            Check(!((Button)editor.FindName("Export")).IsEnabled && !((Button)editor.FindName("Preview")).IsEnabled &&
                !((Button)editor.FindName("Play")).IsEnabled,"Empty selection blocks playback and export");
            toggle(2);
            toggle(1);
            Snap(window,"editor-idle");
            var discordLength = (Button)editor.FindName("DiscordLength");
            var duration = (Slider)editor.FindName("Duration");
            Check(discordLength.IsEnabled && discordLength.ActualWidth > 40 &&
                duration.Maximum == 10 && duration.Value == 10 &&
                lanes.All(w => w.End-w.Start == 10*History.Rate),"Ten-second cut and visible Discord preset");
            var discordWarning = (FrameworkElement)editor.FindName("DiscordWarning");
            Check(discordWarning.Visibility == Visibility.Visible && discordWarning.ActualWidth > 0 &&
                discordWarning.ActualHeight > 0 && ((Button)editor.FindName("Export")).IsEnabled,
                "Show the Discord warning without blocking the ten-second mix export");
            var removeClip = (Button)editor.FindName("EditorDelete");
            Check(removeClip != null && removeClip.ActualWidth > 50,"Visible editor Delete button");
            removeClip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Grid)window.FindName("DeletePanel")).Visibility == Visibility.Visible &&
                (string)((TextBlock)window.FindName("DeleteName")).ToolTip == clip.Folder,
                "Confirmation targets the edited recording");
            Snap(window,"editor-delete");
            Click(window,"CancelDelete");
            Check(lanes[1].IsSelected && lanes[2].IsSelected && lanes[0].Start == begin,
                "Cancel preserves the selection and the mix");
            var pair = new[] { clip.Tracks[2],clip.Tracks[4] }
                .Select(f => new TrackOverview(f,System.Threading.CancellationToken.None)).ToArray();
            var mixed = Start(shell,(Button)editor.FindName("Preview"),
                Clips.Selection(TrackMix.Cut(pair,begin,Clips.Limit),0,Clips.Limit));
            mixed.Advance(History.Rate);
            Until(() => lanes.All(l => l.Playhead == begin+History.Rate),"Mixed preview cursor");
            Snap(window,"editor");
            var mixExport = (Button)editor.FindName("Export");
            mixExport.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => mixExport.IsEnabled && mixed.Stopped,"Export a two-track mix");
            var mixFile = Directory.GetFiles(clip.Folder,"Mix - cut *.mp3").Single();
            var mixPcm = AudioFile.Decode(mixFile,11*History.Rate,false,System.Threading.CancellationToken.None);
            Check(mixPcm.Length >= 20*History.Rate && mixPcm.Length < 20.2*History.Rate,
                "Ten-second mix export with encoder padding");
            Check(new ClipRemoval(clip,folder).Mp3s == 6,"Allow removing a clip with a mix, preserving deletion guards");
            ((Button)editor.FindName("Solo2")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(lanes[2].IsSelected && !lanes[0].IsSelected && lanes[2].Start == begin,"Select app without losing range");
            var fullButton = (Button)editor.FindName("Play");
            var previewButton = (Button)editor.FindName("Preview");
            var chosenPcm = Clips.ReadWave(clip.Tracks[2]);
            var all = Start(shell,fullButton,chosenPcm);
            Check(chosenPcm.Length > 2*Clips.Limit,"Test full playback beyond the preview duration");
            all.Advance(History.Rate);
            Until(() => lanes.All(l => l.Playhead == History.Rate),"Moving playback line over all lanes");
            all.Advance(11*History.Rate);
            Until(() => lanes.All(l => l.Playhead == 11*History.Rate),"Whole-track line exceeds preview duration");
            var part = Start(shell,previewButton,Clips.Selection(chosenPcm,begin,Clips.Limit));
            Check(all.Stopped && fullButton.Content.ToString() == "Play", "Switch without overlapping playback");
            all.Advance(0);
            part.Advance(2*History.Rate);
            Until(() => lanes.All(l => l.Playhead == begin + 2*History.Rate), "Offset playback from the trim start");
            discordLength.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => part.Stopped && lanes.All(w => w.Playhead < 0),"Discord preset stops a stale preview");
            Check(lanes[0].End == begin + Clips.Limit,
                "Discord preserves the suggested end across solo and track changes");
            begin = lanes[0].Start;
            Check(duration.Value == 4.9 && lanes.All(w => w.Start == begin && w.End-begin == Clips.DiscordLimit),
                "Discord preset applies exactly 4.9 seconds to all tracks");
            Check(discordWarning.Visibility != Visibility.Visible,"Discord preset clears the length warning");
            part = Start(shell,previewButton,Clips.Selection(chosenPcm,begin,Clips.DiscordLimit));
            duration.Value = 1.75;
            Check(lanes.All(w => w.Start == begin && w.End - w.Start == 77175),"Shared fine-grained trim");
            Until(() => part.Stopped && lanes.All(w => w.Playhead < 0),"Changing trim stops a stale preview");
            var shortCut = Start(shell,previewButton,Clips.Selection(chosenPcm,begin,77175));
            shortCut.Finish = true;
            Until(() => previewButton.Content.ToString() == "Preview" && lanes.All(w => w.Playhead < 0),
                "Natural completion resets button and position");
            var playWhileEditing = Start(shell,fullButton,chosenPcm);
            duration.Value = 1.5;
            duration.Value = 1.75;
            playWhileEditing.Advance(History.Rate);
            Until(() => !playWhileEditing.Stopped && lanes.All(l => l.Playhead == History.Rate),
                "Full playback continues while moving the trim handles");
            lanes[2].Wheel(0,1920,false);
            Check(lanes.All(l => l.ViewFrames == History.Rate/4 && l.Start == begin && l.End-l.Start == 77175),
                "Zoomed view can be narrower than the selection without shortening the export");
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
            Check(cut.Length > 34000 && cut.Length < 39000, "Export trimmed application MP3 while zoomed");
            Check(sounds == 2,"Manual soundboard exports do not play the recording cue");
            string other = Path.Combine(folder,"Studio sample.wav");
            Clips.WriteWave(other,speech);
            var before = File.ReadAllBytes(other);
            var choice = shell.SelectCustomSound(other);
            Until(() => choice.IsCompleted,"Read custom sound");
            var savedSound = Settings.Load(folder,folder);
            Check(savedSound.SaveSound == "Custom" && savedSound.CustomSound == other,"Remember custom sound");
            Click(window,"TonePreview");
            Until(() => sounds == 3 && tonePreview.IsEnabled,"Play custom preview");
            Check(heard.Length == 3 * History.Rate * 2 && heard[0] == 0 && heard.Last() == 0,"Cap and fade custom sound");
            string corrupt = Path.Combine(folder,"empty.wav");
            File.WriteAllBytes(corrupt,new byte[0]);
            choice = shell.SelectCustomSound(corrupt);
            Until(() => choice.IsCompleted,"Reject broken custom sound");
            Check(config.CustomSound == other,"Malformed sound must not overwrite the working choice");

            shell.OpenClip(other);
            var wave = (Wave)editor.FindName("Wave0");
            Until(() => wave.HasPeaks,"Open a standalone WAV");
            Check(wave.IsSelected && wave.Start == 0 && wave.End == Clips.Limit,"Select the first ten seconds of an import");
            discordWarning = (FrameworkElement)editor.FindName("DiscordWarning");
            wave.Start = 2 * History.Rate;
            // Check individual frames before rounding the duration for display.
            foreach (int delta in new[] { -1, 1, 0 })
            {
                wave.End = wave.Start + Clips.DiscordLimit + delta;
                wave.Edited();
                Check((discordWarning.Visibility == Visibility.Visible) == (delta > 0),
                    "Discord warning follows exact waveform length at frame offset " + delta);
            }
            wave.End = wave.Start + Clips.Limit;
            wave.Edited();
            ((Button)editor.FindName("DiscordLength")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(wave.Start == 2*History.Rate && wave.End-wave.Start == Clips.DiscordLimit,
                "Discord preserves the start of an imported selection");
            var discordExport = (Button)editor.FindName("Export");
            discordExport.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => discordExport.IsEnabled,"Export the Discord preset");
            string discordFile = Directory.GetFiles(Path.Combine(folder,"Exports"),"Studio sample - cut *.mp3").Single();
            var discordPcm = AudioFile.Decode(discordFile,5*History.Rate,false,System.Threading.CancellationToken.None);
            Check(discordPcm.Length >= 2*Clips.DiscordLimit && discordPcm.Length <= 10*History.Rate,
                "Discord preset export stays within five seconds including padding");
            var importedPlay = Start(shell,(Button)editor.FindName("Play"),speech);
            importedPlay.Advance(3*History.Rate);
            Until(() => wave.Playhead == 3*History.Rate, "Imported full playback cursor");
            Snap(window,"import");
            ((Slider)editor.FindName("Duration")).Value = 1.25;
            var write = (Button)editor.FindName("Export");
            write.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => write.IsEnabled,"Export a crop from an imported WAV");
            string output = Directory.GetFiles(Path.Combine(folder,"Exports"),"Studio sample - cut *.mp3")
                .Single(path => path != discordFile);
            var roundtrip = AudioFile.Decode(output,2*History.Rate,false,System.Threading.CancellationToken.None);
            Check(roundtrip.Length >= 1.24 * 88200 && roundtrip.Length < 1.36 * 88200, "Trim duration survives MP3 export");
            Check(before.SequenceEqual(File.ReadAllBytes(other)) && Clip.Recent(folder).Length == 1,
                "Keep external file intact and out of the recording library");
            shell.OpenClip(output);
            wave = (Wave)editor.FindName("Wave0");
            Until(() => wave.HasPeaks,"Reopen exported MP3");
            Check(wave.End == roundtrip.Length/2, "Short MP3 loads at its own duration");
            Check(((FrameworkElement)editor.FindName("DiscordWarning")).Visibility != Visibility.Visible,
                "Opening a short MP3 leaves the Discord warning hidden");
            ((Slider)editor.FindName("Duration")).Value = .25;
            ((Button)editor.FindName("DiscordLength")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(wave.Start == 0 && wave.End == roundtrip.Length/2,"Discord clamps to the exact short MP3 length");
            string longer = Path.Combine(folder,"Voice recording.wav");
            var three = new short[speech.Length * 3];
            for (int j = 0; j < 3; j++) speech.CopyTo(three,speech.Length*j);
            Clips.WriteWave(longer,three);
            shell.OpenFiles(new[] { other, longer });
            var second = (Wave)editor.FindName("Wave1");
            wave = (Wave)editor.FindName("Wave0");
            Until(() => second.HasPeaks && wave.HasPeaks,"Import multiple participant files");
            Check(wave.IsSelected && second.IsSelected && wave.Start == second.Start,"Aligned speaker selection");
            ((Button)editor.FindName("Solo0")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var padded = new short[three.Length];
            speech.CopyTo(padded,0);
            var paddedPlayback = Start(shell,(Button)editor.FindName("Play"),padded);
            second.Chosen();
            Check(wave.IsSelected && !second.IsSelected,"Focusing a waveform leaves mix intact");
            ((Button)editor.FindName("Track1")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => paddedPlayback.Stopped,"Changing included lanes stops playback");
            ((Button)editor.FindName("Track0")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(second.IsSelected && !wave.IsSelected,"Remove a single speaker");
            DragSelection(window,wave,second,(Wave)editor.FindName("Detail"));
            shell.OpenClip(longer);
            var detail = (Wave)editor.FindName("Detail");
            wave = (Wave)editor.FindName("Wave0");
            Until(() => detail.HasPeaks && wave.HasPeaks, "Long imports have a fine trim view");
            Check(wave.Start == 0 && wave.End == Clips.Limit,"No stale render callback on reopen");
            wave.Start = 19 * History.Rate;
            wave.End = 21 * History.Rate;
            wave.Edited();
            Check(detail.Start == 5 * History.Rate && detail.End == 7 * History.Rate, "Detail recenters on a distant selection");
            detail.End -= 4410;
            detail.Edited();
            Check(wave.End == 21 * History.Rate - 4410, "Fine trim updates full selection");
            var detailed = Start(shell,(Button)editor.FindName("Preview"),
                Clips.Selection(three,wave.Start,wave.End-wave.Start));
            detailed.Advance(History.Rate);
            Until(() => wave.Playhead == 20*History.Rate && detail.Playhead == 6*History.Rate,
                "Detail and overview agree on the same absolute playback time");
            Snap(window,"detail");
            detail.Wheel(detail.ActualWidth/2,480,false);
            Check(detail.ViewStart == History.Rate*9/2 && detail.ViewFrames == 3*History.Rate &&
                wave.ViewFrames == three.Length/2 && detail.Playhead == 6*History.Rate,
                "Zooming fine trim keeps overview, selection and preview intact");
            wave.Wheel(wave.ActualWidth*20/36,240,false);
            Check(wave.ViewFrames == 18*History.Rate && detail.ViewFrames == 3*History.Rate &&
                wave.Start == 19*History.Rate && wave.End == 21*History.Rate-4410,
                "Independent overview zoom on a long import");
            ((Button)editor.FindName("ZoomFit")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(wave.ViewStart == 0 && wave.ViewFrames == three.Length/2 && detail.ViewStart == 0 &&
                detail.ViewFrames == 12*History.Rate && !detailed.Stopped,"Fit restores both zoom levels");
            for (int j = 0; j < 15; j++) shell.OpenClip(j%2 == 0 ? other : output);
            shell.OpenClip(clip.Folder);
            Until(() => detailed.Stopped,"Opening another clip cancels playback");
            Until(() => ((Wave)editor.FindName("Wave3")).HasPeaks, "Folder drop restores all tracks after rapid imports");
            shell.OpenClip(clip.Tracks[3]);
            Until(() => ((Wave)editor.FindName("Wave3")).HasPeaks, "Opening an original restores sibling tracks");
            Check(((Button)editor.FindName("Track0")).ToolTip.ToString().Contains(Clip.FileName(clip.Tracks[3])),
                "Requested original is selected first");
            shell.OpenClip(corrupt);
            Until(() => ((TextBlock)window.FindName("Message")).Text.Contains("unavailable"), "Broken file reports a useful message");
            Check(!((Button)editor.FindName("Export")).IsEnabled, "Broken source disables export");

            shell.OpenClip(clip.Folder);
            var previous = (Button)editor.FindName("EditorPrevious");
            Check(!previous.IsEnabled,"Single recording has no previous clip");
            shell.SetTone("Off");
            shell.Save();
            Until(() => previous.IsEnabled && Clip.Recent(folder).Length == 2, "Newer save enables Previous");
            Check(recentCount.Text == "2","Saving from the editor updates the recent count");
            Check(sounds == 3, "Muted saves stay silent");
            var silent = shell.Audio.Mic = new Channel(-1,"Microphone",null,15,() => false) { Ready = true };
            silent.ObserveGate(true,History.Now-441);
            silent.ObserveGate(false,History.Now);
            shell.Save();
            Until(() => Clip.Recent(folder).Length == 3 &&
                ((TextBlock)window.FindName("Message")).Text.Contains("mic was silent"),"Warn if the key was held with no signal");
            var ordered = Clip.Recent(folder);
            previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => ((Wave)editor.FindName("Wave0")).HasPeaks,"Navigate to middle clip");
            var stamp = (TextBlock)editor.FindName("EditorStamp");
            var next = (Button)editor.FindName("EditorNext");
            Check((string)stamp.ToolTip == ordered[1].Folder && next.IsEnabled &&
                ((Button)editor.FindName("EditorPrevious")).IsEnabled,"Both directions on middle recording");
            Snap(window,"wide",1260,760);
            Snap(window,"navigation");
            Check(next.TranslatePoint(new Point(next.ActualWidth,0),editor).X+10 <
                ((FrameworkElement)stamp.Parent).TranslatePoint(new Point(0,0),editor).X,"Navigation clears editor title");
            var silentClip = ordered.First();
            Check(silentClip.MicStatus == MicIssue.HeldSilent,"Silent hold reason survives a library refresh");
            shell.Edit(silentClip);
            Check(editor.Children.OfType<TextBlock>().Any(t => t.Text == silentClip.MicNotice),
                "Editor explains the missing microphone track");
            shell.SetTone("Prism");
            sources.Clear();
            shell.Audio.Mic = null;
            shell.Audio.Pc = Source("PC audio",-2,start,new short[88200]);
            shell.Save();
            Until(() => ((TextBlock)window.FindName("Message")).Text.Contains("No sound"), "Silent buffer rejects save");
            Check(sounds == 3,"No success notification on a failed save");
            Click(window,"Pause");
            Check(shell.Audio.Paused && shell.Audio.Pc == null,"Pause discards replay");
            Check(!shell.TalkHeld(k => k == 5), "Pause clears the last imported Discord shortcut");
            Check(Settings.Load(folder,folder).Paused,"Pause persists");
            Volume(shell,editor,folder);
            ((TextBox)window.FindName("Seconds")).Text = "43";
            window.Close();
            Check(Settings.Load(folder,folder).Seconds == 43,"Save typed duration on close");
            application.Shutdown();
            Console.WriteLine("UI, burst dragging and trim handles, whole-track playback, exact preview PCM, synchronized playheads, imports, rapid reopen, sound cues and pause passed.");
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
