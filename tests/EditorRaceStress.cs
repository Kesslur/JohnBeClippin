// Reproduce slow device and encoder races with an offscreen WPF editor.
// All audio, including the output passed to the fake device, is synthetic.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using JohnBeClippin;

internal static class EditorRaceStress
{
    const int Rate = History.Rate;
    static Shell shell;
    static StackPanel editor;
    static string root;
    static readonly FieldInfo Pending = typeof(Shell).GetField("work",BindingFlags.NonPublic | BindingFlags.Instance);
    static int Work { get { return (int)Pending.GetValue(shell); } }
    static string Notice { get { return ((TextBlock)shell.Window.FindName("Message")).Text; } }
    static Wave Wave { get { return (Wave)editor.FindName("Wave0"); } }

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static void Until(Func<bool> done, string reason)
    {
        if (done()) return;
        var frame = new DispatcherFrame();
        var watch = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += delegate { if (done() || watch.ElapsedMilliseconds > 15000) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(done(), reason + " (" + Notice + ")");
    }

    static void Click(string name)
    {
        var button = (Button)editor.FindName(name);
        Check(button.IsEnabled, name + " unexpectedly disabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static string Source(string name, int hz)
    {
        string path = Path.Combine(root,name+".wav");
        var samples = new short[4*Rate];
        for (int i=0; i<samples.Length; i++)
            samples[i] = (short)(3500*Math.Sin((i/2)*hz*2*Math.PI/Rate));
        Clips.WriteWave(path,samples);
        return path;
    }

    static void Open(string path, double seconds)
    {
        shell.Edit(new Clip { Folder=root, Tracks=new[] {path} });
        Until(() => Wave.HasPeaks,"Load "+path);
        ((Slider)editor.FindName("Duration")).Value=seconds;
    }

    // The first device callback deliberately ignores cancellation until its
    // replacement is waiting. No obsolete player should reach the device.
    static void SlowDevice(string a, string b)
    {
        Open(a,.4);
        int calls=0, active=0, overlap=0, matched=0;
        var release = new ManualResetEventSlim(false);
        var done = new ManualResetEventSlim(false);
        var expected = Clips.Selection(Clips.ReadWave(b),Rate/3,Rate/2);
        var bytes = new byte[expected.Length*2];
        Buffer.BlockCopy(expected,0,bytes,0,bytes.Length);
        shell.PlaybackOutput = delegate(Stream pcm,int count,Action<int> report,CancellationToken cancel)
        {
            if (Interlocked.Increment(ref active)!=1) Interlocked.Increment(ref overlap);
            try
            {
                if (Interlocked.Increment(ref calls)==1)
                {
                    release.Wait(15000);
                    report(Rate);
                    throw new IOException("Obsolete output callback");
                }
                using (var output = new MemoryStream())
                {
                    pcm.CopyTo(output,137);
                    if (count==Rate/2 && bytes.SequenceEqual(output.ToArray()))
                        Interlocked.Increment(ref matched);
                }
                report(Rate/4);
                cancel.WaitHandle.WaitOne(15000);
                done.Set();
            }
            finally { Interlocked.Decrement(ref active); }
        };
        Click("Play");
        Until(() => Volatile.Read(ref calls)==1,"Start synthetic output");
        try
        {
            for (int i=0;i<150;i++)
            {
                Click(i%2==0 ? "Preview" : "Play");
                Click(i%2==0 ? "ZoomIn" : "ZoomOut");
            }
            shell.OpenFiles(new[] { a,b });
            shell.OpenClip(a);
            shell.OpenClip(b);
            Until(() => Wave.HasPeaks,"Final import");
            Wave.Start = Rate/3;
            Wave.End = Rate/3 + Rate/2;
            Wave.Edited();
            Click("Preview");
        }
        finally { release.Set(); }
        Until(() => Wave.Playhead==Rate/3+Rate/4,"New preview owns the cursor");
        Check(calls==2 && matched==1 && overlap==0 && !Notice.Contains("Obsolete output callback"),
            "Canceled devices must not overlap, steal the new preview or report stale errors");
        Click("Preview");
        Until(() => done.IsSet && Volatile.Read(ref active)==0,"Stop synthetic playback");
        release.Dispose();
        done.Dispose();
    }

    // Simulate two slow saves without sleeping or depending on disk speed.
    // Attribute each export to the cut that was active when the user clicked.
    static void SlowEncoder(string a, string b, string c)
    {
        object encoder=typeof(Clips).GetField("Encoder",BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        int queued;
        bool explained;
        string fresh;
        lock (encoder)
        {
            Open(a,.4);
            Click("Export");
            ((Slider)editor.FindName("Duration")).Value=1.8;
            Open(b,1.2);
            Click("Export");
            Check(Work==2,"Two independent exports should be able to finish");
            Open(c,.7);
            Click("Export");
            queued=Work;
            explained=Notice.IndexOf("in progress",StringComparison.OrdinalIgnoreCase)>=0;
            var broken=Path.Combine(root,"Missing.wav");
            shell.Edit(new Clip { Folder=root, Tracks=new[] {broken} });
            Until(() => Notice.Contains("unavailable"),"New clip reports its own error");
            fresh=Notice;
        }
        Until(() => Work==0,"Encoder queue drains");
        var files=Directory.GetFiles(root,"*.mp3");
        Check(queued==2 && explained && files.Length==2 && Notice==fresh,
            String.Format("Export pressure: {0} pending, {1} files, busy explanation={2}, new notice preserved={3}",
                queued,files.Length,explained,Notice==fresh));
        foreach (var path in files)
        {
            double seconds=AudioFile.Decode(path,Rate*3,false,CancellationToken.None).Length/(2.0*Rate);
            string name=Path.GetFileName(path);
            double expected=name.StartsWith("First - cut ") ? .4 : name.StartsWith("Second - cut ") ? 1.2 : 10;
            Check(seconds>=expected-.01 && seconds<expected+.1,"Wrong export after changing clips: "+name);
        }
        Open(c,.7);
        File.SetLastWriteTimeUtc(c,File.GetLastWriteTimeUtc(c).AddMinutes(-2));
        Click("Export");
        Open(b,.5);
        Until(() => Work==0,"Stale export rejection");
        Check(((Border)shell.Window.FindName("Notice")).Visibility==Visibility.Collapsed,
            "An old export error appeared over a new editor");
        Click("Export");
        Until(() => Work==0,"Export after failed writer");
        Check(Directory.GetFiles(root,"*.mp3").Length==3,"Writer did not recover");
    }

    // Two writers pick the same output name. Neither may replace an existing
    // MP3 or expose a partial file, even if both begin from an empty folder.
    static void SamePath(string a)
    {
        var target=Path.Combine(root,"Shared.mp3");
        var pcm=Clips.ReadWave(a);
        int successes=0, conflicts=0;
        Parallel.For(0,6,i =>
        {
            try { Clips.Export(target,pcm,0,Rate/4); Interlocked.Increment(ref successes); }
            catch (IOException) { Interlocked.Increment(ref conflicts); }
        });
        Check(successes==1 && conflicts==5 && Directory.GetFiles(root,"*.mp3").Length==4 &&
            AudioFile.Decode(target,Rate,false,CancellationToken.None).Length>=Rate/2,
            "Collision should leave exactly one complete MP3 and no temporary files");
    }

    [STAThread]
    static int Main()
    {
        string home=Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        root=Path.Combine(home,"EditorRace-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            shell=new Shell(new Settings { Folder=root },true);
            editor=(StackPanel)shell.Window.FindName("Editor");
            string a=Source("First",240), b=Source("Second",430), c=Source("Third",900);
            SlowDevice(a,b);
            SlowEncoder(a,b,c);
            SamePath(a);
            shell.Window.Close();
            app.Shutdown();
            Console.WriteLine("Editor race tests passed: 150 player switches, slow exports, stale callbacks and six colliding writers.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && String.Equals(Path.GetDirectoryName(root),home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(root).StartsWith("EditorRace-",StringComparison.Ordinal))
                Directory.Delete(root,true);
        }
    }
}
