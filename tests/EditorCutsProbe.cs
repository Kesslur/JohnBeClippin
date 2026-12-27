// Exercise the real editor controls offscreen. All sources, playback, settings
// and exports are synthetic. No window, audio device or file picker is opened.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JohnBeClippin;

internal static class EditorCutsProbe
{
    const int Rate = History.Rate;
    static Shell shell;
    static StackPanel editor;

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void Until(Func<bool> ready, string reason)
    {
        if (ready()) return;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        int ticks = 0;
        timer.Tick += delegate { if (ready() || ++ticks > 1000) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(ready(),reason);
    }

    static Button Control(string name) { return (Button)editor.FindName(name); }
    static Wave Lane(int n = 0) { return (Wave)editor.FindName("Wave"+n); }

    static void Click(string name)
    {
        var button = Control(name);
        Check(button != null && button.IsEnabled && button.Visibility == Visibility.Visible,
            "Expected active " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void Select(int start, int end)
    {
        var wave = Lane();
        wave.Start = start;
        wave.End = end;
        wave.Edited();
    }

    static void ExpectRange(int total, int start, int end, string reason)
    {
        var wave = Lane();
        var length = (Slider)editor.FindName("Duration");
        Check(wave.HasPeaks && wave.ViewFrames == total && wave.Start == start && wave.End == end &&
            Math.Round(length.Value*Rate) == end-start,reason);
    }

    static void Snap(string name, int width, int height)
    {
        var ui = (FrameworkElement)shell.Window.Content;
        ui.Measure(new Size(width,height));
        ui.Arrange(new Rect(0,0,width,height));
        ui.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(ui);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var f = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png"))) encoder.Save(f);
    }

    // Each second carries a known frequency. The changing amplitude makes
    // edit boundaries easy to inspect in the offscreen waveform as well.
    static Clip Source(string dir, string name, params int[] tones)
    {
        string file = Path.Combine(dir,name+".wav");
        var pcm = new short[2*Rate*tones.Length];
        for (int i=0; i<pcm.Length/2; ++i)
        {
            double t = i/(double)Rate;
            double envelope = 5500 + 11500*Math.Pow(Math.Cos(3.4*t),4) + 3500*Math.Sin(29*t);
            pcm[2*i] = pcm[2*i+1] = (short)(envelope*Math.Sin(2*Math.PI*tones[i/Rate]*t));
        }
        Clips.WriteWave(file,pcm);
        return new Clip { Folder = dir, Tracks = new[] { file }, Imported = true };
    }

    // Project a quarter-second of PCM onto sine and cosine to tolerate
    // MP3 encoder delay while distinguishing the removed and inserted audio.
    static void Tone(short[] pcm, double at, int hz)
    {
        double a=0, b=0;
        int first=(int)Math.Round(at*Rate), count=Rate/4;
        for (int i=0; i<count; ++i)
        {
            double phase=2*Math.PI*hz*i/Rate;
            a+=pcm[2*(first+i)]*Math.Cos(phase);
            b+=pcm[2*(first+i)]*Math.Sin(phase);
        }
        Check(2*Math.Sqrt(a*a+b*b)/count > 1500,"Missing " + hz + " Hz tone at " + at + " seconds");
    }

    static short[] Preview(int expectedFrames)
    {
        short[] heard = null;
        shell.PlaybackOutput = delegate(Stream input,int frames,Action<int> report,CancellationToken token)
        {
            using (var reader = new BinaryReader(input,System.Text.Encoding.UTF8,true))
            {
                var data = reader.ReadBytes(frames*4);
                heard = new short[data.Length/2];
                Buffer.BlockCopy(data,0,heard,0,data.Length);
                report(frames);
            }
        };
        Click("Preview");
        Until(() => heard != null && Control("Preview").Content.ToString() == "Preview","Preview did not finish");
        Check(heard.Length == expectedFrames*2,"Preview length");
        return heard;
    }

    static void Choose(Clip donor)
    {
        Check(Control("AddAudio").IsEnabled,"Add audio is available on the current timeline");
        var before = Lane();
        shell.BeginAdd(donor);
        Until(() => Control("CancelAdd") != null && Lane() != null && Lane() != before &&
            Lane().HasPeaks,"Load donor for trimming");
        Select(Rate,3*Rate);
    }

    static void Commit(string button)
    {
        var before = Lane();
        Click(button);
        Until(() => (Control("CancelAdd") == null || Control("CancelAdd").Visibility != Visibility.Visible) &&
            Lane() != null && Lane() != before && Lane().HasPeaks &&
            Lane(1) != null && Lane(1).HasPeaks,"Finish "+button);
        Check(Lane().IsSelected && Lane(1).IsSelected,"Include original and added audio");
    }

    static void Run(string dir)
    {
        var original = Source(dir,"Voice clip",440,440,660,660,880,880);
        var donor = Source(dir,"Sound effect",260,1320,1320,260,260);
        var files = original.Tracks.Concat(donor.Tracks).ToArray();
        var before = files.Select(File.ReadAllBytes).ToArray();
        shell.Edit(original);
        Until(() => Lane().HasPeaks,"Load original");
        Select(2*Rate,4*Rate);
        Click("CutOut");
        ExpectRange(4*Rate,0,4*Rate,"Remove middle and select the complete joined result");
        Snap("cut",1100,680);
        var cut = Preview(4*Rate);
        Tone(cut,.5,440);
        Tone(cut,2.5,880);
        Click("UndoEdit");
        ExpectRange(6*Rate,2*Rate,4*Rate,"Undo restores the exact range");
        Tone(Preview(2*Rate),.5,660);
        Click("RedoEdit");
        ExpectRange(4*Rate,0,4*Rate,"Redo restores cut");
        Select(Rate,2*Rate);
        Choose(donor);
        Snap("add-audio",676,820);
        Click("CancelAdd");
        ExpectRange(4*Rate,Rate,2*Rate,"Cancel returns to the previous cut and selection");
        Click("UndoEdit");
        ExpectRange(6*Rate,2*Rate,4*Rate,"Cancel preserves earlier undo history");
        Click("RedoEdit");

        Select(0,2*Rate);
        Click("KeepOnly");
        ExpectRange(2*Rate,0,2*Rate,"Keep just the first two seconds");
        Choose(donor);
        Commit("InsertAudio");
        ExpectRange(4*Rate,0,4*Rate,"Both parts are highlighted for export");
        Snap("combined",1100,710);
        var mix = Preview(4*Rate);
        Tone(mix,.5,440);
        Tone(mix,2.5,1320);
        Click("Track1");
        var solo = Preview(4*Rate);
        Check(solo.Skip(5*Rate).All(s=>s==0),"Original lane is silent during the insert");
        Click("Track1");
        Click("Export");
        Until(() => Control("Export").IsEnabled,"Wait for combined export");
        string output = Directory.GetFiles(Path.Combine(dir,"Exports"),"*.mp3").Single();
        var mp3 = AudioFile.Decode(output,5*Rate,false,CancellationToken.None);
        Check(mp3.Length>=8*Rate && mp3.Length<8.2*Rate,"Combined MP3 duration including padding");
        Tone(mp3,.5,440);
        Tone(mp3,2.5,1320);

        Click("UndoEdit");
        ExpectRange(2*Rate,0,2*Rate,"Undo removes the insert");
        Click("RedoEdit");
        Check(Lane(1)!=null && Lane(1).HasPeaks,"Redo restores the second lane");
        Click("UndoEdit");
        Select(Rate/2,3*Rate/2);
        Choose(donor);
        Commit("ReplaceAudio");
        Select(0,3*Rate);
        ExpectRange(3*Rate,0,3*Rate,"Replace one second with two");
        var replacement = Preview(3*Rate);
        Tone(replacement,.125,440);
        Tone(replacement,1,1320);
        Tone(replacement,2.625,440);
        Check(!Control("RedoEdit").IsEnabled,"New edit invalidates the undone insert");
        Click("UndoEdit");
        Select(0,2*Rate);
        Choose(donor);
        Commit("LayerAudio");
        ExpectRange(2*Rate,0,2*Rate,"Layer leaves the existing duration intact");
        var layered = Preview(2*Rate);
        Tone(layered,.5,440);
        Tone(layered,.5,1320);
        ((Slider)editor.FindName("TrackGain1")).Value = -6;
        Click("Track0");
        Select(Rate/2,Rate);
        Click("CutOut");
        ExpectRange(3*Rate/2,0,3*Rate/2,"Cut across current and muted tracks");
        Check(!Lane().IsSelected && Lane(1).IsSelected &&
            ((Slider)editor.FindName("TrackGain1")).Value == -6,"A cut preserves volume and mute");
        Click("Track0");
        layered = Preview(3*Rate/2);
        Tone(layered,.75,440);
        Tone(layered,.75,1320);

        Click("UndoEdit");
        Click("UndoEdit");
        Select(Rate,2*Rate);
        Choose(donor);
        Commit("LayerAudio");
        ExpectRange(3*Rate,Rate,3*Rate,"Layer can extend beyond the original");
        var extended = Preview(2*Rate);
        Tone(extended,.25,440);
        Tone(extended,.25,1320);
        Tone(extended,1.25,1320);

        // A selection can still be rendering on the worker when Cancel is pressed.
        Choose(donor);
        Click("InsertAudio");
        Click("CancelAdd");
        ExpectRange(3*Rate,Rate,3*Rate,"Cancel during insert restores the destination");
        Tone(Preview(2*Rate),1.25,1320);
        Check(Lane(2) == null,"A late worker must not append audio after cancel");
        var tiny = Path.Combine(dir,"Short effect.wav");
        Clips.WriteWave(tiny,new short[Rate/10]);
        shell.BeginAdd(new Clip { Folder = dir, Tracks = new[] { tiny }, Imported = true });
        Until(() => Lane().HasPeaks,"Open a 50 ms effect");
        Commit("ReplaceAudio");
        Check(Lane().End-Lane().Start == Rate/20 && ((Slider)editor.FindName("Duration")).Value == .05,
            "Short replacements retain their exact duration");
        for (int i=0; i<files.Length; ++i)
            Check(File.ReadAllBytes(files[i]).SequenceEqual(before[i]),"Original changed on disk");
    }

    static void Recording(string dir)
    {
        string folder = Path.Combine(dir,"Clip 2026-01-01  01-02-03.000");
        string tracks = Directory.CreateDirectory(Path.Combine(folder,"Tracks")).FullName;
        Source(tracks,"PC audio",Enumerable.Repeat(440,36).ToArray());
        Source(tracks,"Microphone",Enumerable.Repeat(660,36).ToArray());
        Source(tracks,"App - Discord",Enumerable.Repeat(880,36).ToArray());
        var original = Clip.Load(folder);
        shell.Edit(original);
        Until(() => Lane(2).HasPeaks,"Load a multitrack native clip");
        Click("Track2");
        Check(!Lane().IsSelected && Lane(1).IsSelected && Lane(2).IsSelected,"Mic plus app mix");
        Select(14*Rate,21*Rate);
        Click("ZoomIn");
        int before = Lane().ViewStart;
        var fine = (Wave)editor.FindName("Detail");
        Check(fine.HasPeaks && Lane().ViewFrames == 18*Rate,"Zoom a recording");
        Click("CutOut");
        Check(!((Wave)editor.FindName("Detail")).HasPeaks && Lane().End-Lane().Start == Clips.Limit,
            "Shorten across the fine trim threshold and keep the ten-second limit");
        Check(Lane().ViewStart == 5*Rate && Lane().ViewFrames == 18*Rate,"Zoom stays centered on the join");
        Check(!Lane().IsSelected && Lane(1).IsSelected && Lane(2).IsSelected,"Retain mix after cut");
        Click("Track0");
        Check(Lane().IsSelected && !Lane(2).IsSelected,"Retain PC/app overlap rule");
        var heard = Preview(Clips.Limit);
        Tone(heard,2,440);
        Tone(heard,7,660);
        Click("UndoEdit");
        Check(Lane().Start == 14*Rate && Lane().End == 21*Rate && Lane().ViewStart == before &&
            Lane().ViewFrames == 18*Rate && ((Wave)editor.FindName("Detail")).HasPeaks,"Restore zoom and fine trim");
        Choose(original);
        Check(Control("EditorDelete")==null && Control("EditorNext")==null,"Protect destination during insert");
        Click("InsertAudio");
        Until(() => Control("CancelAdd")==null && Lane(3)!=null && Lane(3).HasPeaks,"Insert source as new track");
        ExpectRange(38*Rate,14*Rate,23*Rate,"Join two parts from the same recording");
        Check(Lane(3).IsSelected && !Lane().IsSelected,"New lane is independent of PC mix");
        Click("Track0");
        Check(Lane(3).IsSelected && Lane().IsSelected && !Lane(2).IsSelected,"Added track survives PC/app switch");
        Click("Solo3");
        Click("Export");
        Until(() => Control("Export").IsEnabled,"Export a solo addition into recording folder");
        Check(new ClipRemoval(original,dir).Mp3s == 1,"A new mix still permits guarded recording deletion");
        Click("UndoEdit");
        Click("Track0");
        Select(0,10*Rate);
        Choose(original);
        Click("InsertAudio");
        Until(() => Control("CancelAdd")==null && Lane(3)!=null,"Insert beyond maximum export length");
        Check(Lane().ViewFrames == 38*Rate && Lane().End-Lane().Start == Clips.Limit &&
            Lane().Start < 10*Rate && Lane().End > 10*Rate,"Highlight both sides of a long join");
        Click("DiscordLength");
        Check(Lane().End-Lane().Start == Clips.DiscordLimit,"Discord preset after insertion");
        Click("EditorBack");
        shell.Edit(original);
        Until(() => Lane(2).HasPeaks,"Reopen saved recording");
        Check(Lane().ViewFrames == 36*Rate && Lane(3) == null && !Control("UndoEdit").IsEnabled,
            "Reopening restores originals and clears history");
    }

    [STAThread]
    static int Main()
    {
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string dir = Path.Combine(home,"EditorCuts-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var options = Settings.Load(dir,dir);
            options.Folder = dir;
            shell = new Shell(options,true);
            editor = (StackPanel)shell.Window.FindName("Editor");
            Run(dir);
            Recording(dir);
            shell.Window.Close();
            app.Shutdown();
            Console.WriteLine("Cut, keep, cancel, insert, replace, layer, undo, redo, preview and two-source MP3 passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(dir) && Path.GetDirectoryName(dir) == home.TrimEnd('\\') &&
                Path.GetFileName(dir).StartsWith("EditorCuts-",StringComparison.Ordinal))
                Directory.Delete(dir,true);
        }
    }
}
