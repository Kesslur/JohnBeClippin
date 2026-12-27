// Offline WPF stress scenarios. All input and output stays in an isolated
// temporary fixture under build. No devices, shortcuts, playback or startup.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using JohnBeClippin;

internal static class EditorStress
{
    const int Rate = History.Rate;
    const int LongFrames = 300 * Rate;
    static int checks;
    static StackPanel editor;

    static void Check(bool passed, string description)
    {
        if (!passed) throw new Exception(description);
        checks++;
    }

    static void Until(Func<bool> condition, string reason)
    {
        if (condition()) { checks++; return; }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
        var end = new DispatcherFrame();
        var timeout = Stopwatch.StartNew();
        timer.Tick += delegate
        {
            if (condition() || timeout.ElapsedMilliseconds >= 10000) end.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(end);
        timer.Stop();
        Check(condition(),reason);
    }

    static void Click(Button b)
    {
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static T Named<T>(string id) where T:FrameworkElement
    {
        return (T)editor.FindName(id);
    }

    static string MakeWave(string root, string name, int frames)
    {
        var path = Path.Combine(root,name+".wav");
        var data = new short[frames*2];
        for (int i=0; i<frames; i+=53)
        {
            data[i*2] = (short)(i%11000);
            data[i*2+1] = (short)(-i%9000);
        }
        data[0] = Int16.MinValue;
        data[data.Length-1] = Int16.MaxValue;
        Clips.WriteWave(path,data);
        return path;
    }

    static Clip Fixture(string folder, params string[] files)
    {
        return new Clip { Folder = folder, Tracks = files };
    }

    static void Hammer(Shell shell, string folder, string longPath, string shortPath)
    {
        var longClip = Fixture(folder,longPath);
        var shortClip = Fixture(folder,shortPath);
        for (int i=0; i<60; ++i)
        {
            shell.Edit((i%2)==0 ? longClip : shortClip);
            if (i%3==0) Click(Named<Button>("EditorBack"));
        }

        var pause = new short[2*16*Rate];
        pause[2*12*Rate] = 1234;
        var path = Path.Combine(folder,"Pause before save.wav");
        Clips.WriteWave(path,pause);
        shell.Edit(Fixture(folder,path));
        Until(() => Named<Wave>("Wave0").HasPeaks,"Load a recording ending in silence");
        var paused = Named<Wave>("Wave0");
        int end = 12*Rate+Rate/10;
        Check(paused.Start == end-Clips.Limit && paused.End == end,"Initial cut includes final sound");
        Click(Named<Button>("DiscordLength"));
        Check(paused.Start == end-Clips.DiscordLimit && paused.End == end,"Keep the latest sound after a pause");
        paused.Start = Rate;
        paused.End = 2*Rate;
        paused.Edited();
        Click(Named<Button>("DiscordLength"));
        Check(paused.Start == Rate && paused.End == Rate+Clips.DiscordLimit,"Expand a manual cut at its start");

        var many = Fixture(folder,Enumerable.Range(0,12)
            .Select(i => MakeWave(folder,"App - " + i,13*Rate)).ToArray());
        shell.Edit(many);
        var waves = Enumerable.Range(0,12).Select(i => Named<Wave>("Wave"+i)).ToArray();
        var buttons = Enumerable.Range(0,12).Select(i => Named<Button>("Solo"+i)).ToArray();
        var include = Enumerable.Range(0,12).Select(i => Named<Button>("Track"+i)).ToArray();
        Until(() => waves.All(w=>w.HasPeaks),"Canceled load clobbered latest clip");
        var length = Named<Slider>("Duration");
        var discord = Named<Button>("DiscordLength");
        var warning = Named<FrameworkElement>("DiscordWarning");
        var shift = ((DockPanel)length.Parent).Children.OfType<Button>().Where(b => b != discord).ToArray();
        Check(shift.Length==2,"Time adjustment buttons");
        var random = new Random(207);
        for (int n=0; n<1000; n++)
        {
            int index = random.Next(waves.Length);
            Click(buttons[index]);
            Check(waves[index].IsSelected && waves.Count(w => w.IsSelected) == 1,"Exactly one track selected");
            int added = (index + 1 + random.Next(11)) % 12;
            Click(include[added]);
            Check(waves[index].IsSelected && waves[added].IsSelected && waves.Count(w => w.IsSelected)==2,
                "Add a track while retaining solo source");
            Click(include[index]);
            Check(waves[added].IsSelected && !waves[index].IsSelected,"Remove one of two selected tracks");
            if (n%7 == 2)
            {
                Click(discord);
                Check(waves[index].End-waves[index].Start == Clips.DiscordLimit,"Exact preset after switching tracks");
            }
            else length.Value = n%7 == 0 ? .1 : n%7 == 1 ? 10 : .1+random.NextDouble()*9.9;
            Click(shift[n%2]);
            var sample = waves[index];
            Check(sample.Start>=0 && sample.End<=13*Rate && sample.End-sample.Start>=Rate/10 &&
                sample.End-sample.Start<=Clips.Limit,"Trim bounds");
            Check(waves.All(w => w.Start==sample.Start && w.End==sample.End),"Synchronized selection");
            Check((warning.Visibility == Visibility.Visible) == (sample.End-sample.Start > Clips.DiscordLimit),
                "Discord warning follows the selection across track switches, length changes and shifts");
        }

        shell.Edit(shortClip);
        Until(() => Named<Wave>("Wave0").HasPeaks,"Minimum clip load");
        length = Named<Slider>("Duration");
        length.Value = 10;
        Click(Named<Button>("DiscordLength"));
        Check(Named<Wave>("Wave0").Start==0 && Named<Wave>("Wave0").End==Rate/10,"Clamp minimum clip");
    }

    static void ReadFailures(Shell shell, string folder, string longPath, string shortPath)
    {
        string broken = Path.Combine(folder,"Corrupt.wav");
        File.WriteAllText(broken,"not a wave");
        string absent = Path.Combine(folder,"Unavailable.wav");
        // Windows will refuse access to one track. The malformed file, the
        // missing path and the wrong-duration WAV must leave valid lanes usable.
        using (var inaccessible = new FileStream(Path.Combine(folder,"Busy.wav"),
            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
        {
            shell.Edit(Fixture(folder,broken,longPath,absent,shortPath,inaccessible.Name,longPath));
            Until(() => Named<Wave>("Wave5").HasPeaks,"Recover after invalid lanes");
            foreach (int index in new[] {0,2,3,4})
                Check(!Named<Button>("Track"+index).IsEnabled && !Named<Wave>("Wave"+index).HasPeaks &&
                    !Named<Slider>("TrackGain"+index).IsEnabled && !Named<Button>("TrackReset"+index).IsEnabled,
                    "Keep invalid lane disabled");
            var good = Named<Wave>("Wave1");
            Check(good.IsSelected && good.End==LongFrames && good.Start==LongFrames-Clips.Limit,
                "Maximum clip auto-selection");
            var detail = Named<Wave>("Detail");
            Check(detail.HasPeaks && detail.End == 12*Rate && detail.Start == 12*Rate-Clips.Limit,
                "Fine trim at the end of the five-minute recording");
            var length = Named<Slider>("Duration");
            var discord = Named<Button>("DiscordLength");
            Click(discord);
            Check(good.Start==LongFrames-Clips.DiscordLimit && good.End==LongFrames &&
                detail.End==12*Rate && detail.Start==12*Rate-Clips.DiscordLimit,
                "Discord keeps the latest audio in a tail selection and synchronizes fine trim");
            length.Value = 10;
            Check(good.End==LongFrames && good.Start==LongFrames-Clips.Limit,"Restore ten seconds at the end");
            var shifts = ((DockPanel)length.Parent).Children.OfType<Button>().Where(b => b != discord).ToArray();
            for (int i=0; i<LongFrames/4410+5; i++) Click(shifts[1]);
            Check(good.Start==0 && good.End==Clips.Limit,"Clamp beginning");
            Check(detail.Start==0 && detail.End==Clips.Limit,"Fine trim tracks the beginning");
            for (int i=0; i<LongFrames/4410+5; i++) Click(shifts[0]);
            Check(good.Start==LongFrames-Clips.Limit && good.End==LongFrames,"Clamp end");
            shell.Edit(Fixture(folder,absent,broken));
            Until(()=>Named<Border>("TrackRow1").ToolTip != null,"All-broken load settled");
            Check(!Named<Button>("Export").IsEnabled && !Named<Slider>("Duration").IsEnabled &&
                !Named<Button>("DiscordLength").IsEnabled,"Disable editing for an unreadable clip");
        }
    }

    static void FiveMinutePlayback(string path)
    {
        var track = new TrackOverview(path,CancellationToken.None);
        Check(track.Frames == LongFrames && track.SuggestedStart == LongFrames-Clips.Limit,
            "Load five-minute WAV and suggest the final ten seconds");
        var peaks = new int[TrackOverview.Bars];
        track.DetailPeaks(LongFrames - 12*Rate, 12*Rate, peaks);
        Check(peaks.Last()==Int16.MaxValue,"Show the last peak of the recording");
        track.DetailPeaks(0, 12*Rate, peaks);
        Check(peaks[0]==32768,"Handle a full-scale negative peak in fine trim");
        var tracks = new[] { track };
        var tail = TrackMix.Cut(tracks,track.SuggestedStart,Clips.Limit);
        Check(tail.Length == Clips.Limit*2 && tail.Last() == Int16.MaxValue,
            "Read the final stereo sample in a Soundboard cut");
        using (var stream = TrackMix.Full(tracks,LongFrames))
        {
            var block = new byte[16384];
            int bytes = 0, count, last = 0;
            while ((count = stream.Read(block,0,block.Length)) != 0)
            {
                if (bytes == 0) Check(BitConverter.ToInt16(block,0) == Int16.MinValue,"First playback sample");
                bytes += count;
                last = count;
            }
            Check(bytes == LongFrames*4 && BitConverter.ToInt16(block,last-2) == Int16.MaxValue,
                "Stream all five minutes through the final sample");
        }

        // Extend this disposable fixture by one complete frame. All header
        // sizes remain consistent so only the duration limit can reject it.
        using (var f = new BinaryWriter(File.OpenWrite(path)))
        {
            int bytes = (LongFrames+1)*4;
            f.BaseStream.SetLength(44+bytes);
            f.BaseStream.Position = 4;
            f.Write(36+bytes);
            f.BaseStream.Position = 40;
            f.Write(bytes);
        }
        bool rejected = false;
        try { new TrackOverview(path,CancellationToken.None); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected,"Reject a native recording one frame over five minutes");
    }

    static void Replacement(Shell shell, string folder)
    {
        // A WAV from a different recording replaces the original while the
        // waveform remains on screen. Its duration still includes the selection.
        string path = MakeWave(folder,"Original",Rate);
        shell.Edit(Fixture(folder,path));
        Until(() => Named<Wave>("Wave0").HasPeaks,"Load original");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-5));
        var button = Named<Button>("Export");
        Click(button);
        Until(()=>button.IsEnabled,"Same-length stale export finished");
        Check(Directory.GetFiles(folder,"*.mp3").Length==0,"Export ignored the changed modification stamp");
        shell.Edit(Fixture(folder,path));
        Until(() => Named<Wave>("Wave0").HasPeaks,"Load updated original");
        var timestamp = File.GetLastWriteTimeUtc(path);
        string replacement = MakeWave(folder,"Replacement",Rate*2);
        File.Copy(replacement,path,true);
        File.SetLastWriteTimeUtc(path,timestamp);
        button = Named<Button>("Export");
        Click(button);
        Until(()=>button.IsEnabled,"Export finished");
        Check(Directory.GetFiles(folder,"*.mp3").Length==0,"Export used a replaced WAV with stale waveform data");
        shell.Edit(Fixture(folder,path));
        Until(() => Named<Wave>("Wave0").HasPeaks,"Reopen replaced track");
        button = Named<Button>("Export");
        Click(button);
        Until(()=>button.IsEnabled,"Export recovered");
        Check(Directory.GetFiles(folder,"*.mp3").Length==1,"Reopened track can export");
    }

    [STAThread]
    static int Main()
    {
        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string root = Path.GetFullPath(Path.Combine(home,"EditorStress-"+Guid.NewGuid().ToString("N")));
        try
        {
            Directory.CreateDirectory(root);
            var timer = Stopwatch.StartNew();
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var shell = new Shell(new Settings { Folder=root },true);
            editor = (StackPanel)shell.Window.FindName("Editor");
            string longPath = MakeWave(root,"Long",LongFrames);
            string shortPath = MakeWave(root,"Short",Rate/10);
            Hammer(shell,root,longPath,shortPath);
            ReadFailures(shell,root,longPath,shortPath);
            FiveMinutePlayback(longPath);
            Replacement(shell,root);
            shell.Window.Close();
            app.Shutdown();
            Console.WriteLine("Editor stress passed {0} checks in {1} ms. 60 rapid opens, 1,000 switches, 12 tracks, 0.1–300s.",
                checks,timer.ElapsedMilliseconds);
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && String.Equals(Path.GetDirectoryName(root),home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(root).StartsWith("EditorStress-",StringComparison.Ordinal))
                Directory.Delete(root,true);
        }
    }
}
