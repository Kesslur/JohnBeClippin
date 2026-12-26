// Simulate the recycle destination inside a private temporary directory.
// This suite never calls the user's Recycle Bin, playback devices or settings.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using JohnBeClippin;

internal static class LibraryStress
{
    static Window window;
    static int checks;
    static void Check(bool ok,string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        ++checks;
    }

    static string Make(string root,int number,int frames = 2)
    {
        string folder = Path.Combine(root,"Clip 2000-01-01  00-00-00." + number.ToString("000"));
        string tracks = Directory.CreateDirectory(Path.Combine(folder,"Tracks")).FullName;
        foreach (var name in new[] { "PC audio", "App - Voice" })
        {
            var pcm = new short[2*frames];
            pcm[0] = (short)(1000+number);
            pcm[2] = 1;
            pcm[3] = 2;
            Clips.WriteWave(Path.Combine(tracks,name+".wav"),pcm);
            File.WriteAllBytes(Path.Combine(folder,name+".mp3"),new byte[] { (byte)number });
        }
        File.WriteAllBytes(Path.Combine(folder,"App - Voice - cut 12-34-56-000.mp3"), new byte[] { (byte)number });
        return folder;
    }

    static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void Click(string name) { Click((Button)window.FindName(name)); }

    static Button[] Trash()
    {
        var rows = ((StackPanel)window.FindName("Library")).Children.OfType<DockPanel>();
        return rows.SelectMany(r => r.Children.OfType<Button>())
            .Where(b=> AutomationProperties.GetAutomationId(b) == "DeleteClip").ToArray();
    }

    static void CheckCount(int expected,string reason)
    {
        var count = (TextBlock)window.FindName("RecentClipCount");
        Until(() => count.Text != "…","Saved clip count timed out");
        Check(count.Text == expected.ToString(),reason);
    }

    static bool Open { get { return ((Grid)window.FindName("DeletePanel")).Visibility == Visibility.Visible; } }
    static void Wait() { Until(() => !Open,"Delete UI timed out"); }

    static void Until(Func<bool> ready,string message)
    {
        if (ready()) return;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
        int ticks = 0;
        timer.Tick += delegate { if (++ticks > 600 || ready()) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(ready(),message);
    }

    static void Reject(Action run)
    {
        try { run(); }
        catch (IOException) { checks++; return; }
        throw new Exception("Expected safe refusal");
    }

    static void EditorDelete(Shell shell,string root,string neighbor,string bin)
    {
        var editor = (StackPanel)window.FindName("Editor");
        var clip = Make(root,77,History.Rate*2);
        var track = Path.Combine(clip,"Tracks","PC audio.wav");
        shell.OpenClip(neighbor);
        Check(editor.FindName("EditorDelete")==null,"No deletion outside the clips folder");
        Check(editor.FindName("EditorPrevious")==null && editor.FindName("EditorNext")==null,
            "Recordings outside this library do not navigate it");
        var imported = Path.Combine(root,"Import.wav");
        File.Copy(track,imported);
        shell.OpenClip(imported);
        Check(editor.FindName("EditorDelete")==null,"No deletion for imported audio");
        Check(editor.FindName("EditorPrevious")==null && editor.FindName("EditorNext")==null,
            "No library navigation on standalone imports");

        shell.OpenClip(track);
        var wave = (Wave)editor.FindName("Wave0");
        var gain = (Slider)editor.FindName("TrackGain0");
        var remove = (Button)editor.FindName("EditorDelete");
        Until(()=>wave.HasPeaks && remove != null && remove.IsEnabled,"Open native clip for deletion");
        Check(!((Button)editor.FindName("EditorPrevious")).IsEnabled &&
            !((Button)editor.FindName("EditorNext")).IsEnabled,"No neighbors for a single clip");
        wave.Start = History.Rate/4;
        wave.End = History.Rate;
        wave.Edited();
        gain.Value = 7;
        Func<bool> unchanged = () => editor.Visibility == Visibility.Visible &&
            editor.FindName("Wave0") == wave && wave.Start==History.Rate/4 && wave.End==History.Rate &&
            gain.Value==7 && File.Exists(track);
        Click(remove);
        Check(Open && ((TextBlock)window.FindName("DeleteDetails")).Text.Contains("3 MP3s"),
            "Editor confirms the complete recording and its cuts");
        Click("CancelDelete");
        Check(!Open && unchanged(),"Cancel kept trim and track volume");

        shell.Recycle = path => { throw new IOException("Simulated unavailable bin"); };
        Click(remove); Click("ConfirmDelete"); Wait();
        Check(unchanged() && remove.IsEnabled,"Failed recycle keeps the current edit");

        // Keep the WAV handle open briefly after cancellation, as a slow driver would.
        int stage = 0, attempts = 0;
        shell.PlaybackOutput = (stream,count,report,token) =>
        {
            Volatile.Write(ref stage,1);
            if (!token.WaitHandle.WaitOne(3000)) return;
            Thread.Sleep(80);
            Volatile.Write(ref stage,2);
        };
        shell.Recycle = path =>
        {
            if (path != clip || Interlocked.Increment(ref attempts) != 1 || Volatile.Read(ref stage) != 2)
                throw new IOException("Premature or incorrect recycle request");
            using (File.Open(track,FileMode.Open,FileAccess.Read,FileShare.None)) { }
            Directory.Move(path,Path.Combine(bin,Path.GetFileName(path)));
        };
        var preview = (Button)editor.FindName("Preview");
        Click(preview);
        Until(()=>Volatile.Read(ref stage)==1,"Preview opened its stream");
        Click(remove);
        Until(()=>Open,"Delete during Preview");
        Check((string)preview.Content=="Preview","Confirmation stops playback");
        Click("ConfirmDelete"); Click("ConfirmDelete"); Wait();
        Check(attempts==1 && !Directory.Exists(clip) && Directory.Exists(Path.Combine(bin,Path.GetFileName(clip))),
            "Double confirmation recycles exactly one clip after playback releases its files");
        Check(editor.Visibility==Visibility.Collapsed && ((StackPanel)window.FindName("Home")).Visibility==Visibility.Visible &&
            Trash().Length==0 && Directory.Exists(neighbor) && File.Exists(imported),"Return to the refreshed library");
    }

    static void Navigate(string temp)
    {
        string root = Directory.CreateDirectory(Path.Combine(temp,"Navigation")).FullName;
        string bin = Directory.CreateDirectory(Path.Combine(temp,"NavigationBin")).FullName;
        var clips = Enumerable.Range(100,42).Select(i=>Make(root,i,4410)).ToArray();
        // Incomplete folders on either side of the visible list must not count.
        Directory.CreateDirectory(clips[0]+" (2)");
        Directory.CreateDirectory(Path.Combine(clips[1]+" (2)","Tracks"));
        Directory.CreateDirectory(clips[41]+" (2)");
        var shell = new Shell(new Settings { Folder=root },true);
        shell.Recycle = path => { throw new IOException("Simulated unavailable bin"); };
        window = shell.Window;
        var editor = (StackPanel)window.FindName("Editor");
        Func<string,Button> button = id => (Button)editor.FindName("Editor"+id);
        Func<int,bool> at = i => editor.Visibility==Visibility.Visible &&
            (string)((TextBlock)editor.FindName("EditorStamp")).ToolTip == clips[i];
        Action<int> loaded = i => Until(()=>at(i) && ((Wave)editor.FindName("Wave0")).HasPeaks,
            "Expected editor for "+clips[i]);

        shell.OpenClip(clips[41]);
        Check(Trash().Length==40 && !button("Previous").IsEnabled,"Newest recording has no previous clip");
        CheckCount(42,"Ignore incomplete folders among both recent and older recordings");
        var stale = button("Next");
        // Queue switches faster than the decoder can complete, even beyond Recent clips.
        for (int i=40; i>=0; i--)
        {
            Check(button("Next").IsEnabled,"Next available before oldest");
            Click(button("Next"));
            Check(at(i),"Next uses newest-first order and skips missing Tracks");
        }
        Click(stale);
        loaded(0);
        Check(!button("Next").IsEnabled && button("Previous").IsEnabled,"Oldest recording after stale click");
        Click(button("Previous"));
        loaded(1);
        var gain = (Slider)editor.FindName("TrackGain0");
        gain.Value = -7;
        Click(button("Delete"));
        Check(Open,"Confirm deletion with both neighbors available");
        Click("CancelDelete");
        Check(at(1) && editor.FindName("TrackGain0")==gain && gain.Value==-7,"Cancel does not advance");
        Click(button("Delete")); Click("ConfirmDelete"); Wait();
        Check(at(1) && File.Exists(Path.Combine(clips[1],"PC audio.mp3")) &&
            editor.FindName("TrackGain0")==gain && gain.Value==-7,"Recycle failure does not advance");

        shell.Recycle = path =>
        {
            if (!clips.Contains(path)) throw new IOException("Unexpected recycle target");
            Directory.Move(path,Path.Combine(bin,Path.GetFileName(path)));
        };
        Click(button("Delete"));
        // Saving while the dialog is visible must not shift the delete target.
        var newest = Make(root,142,4410);
        Click("ConfirmDelete"); Wait();
        loaded(0);
        Check(!Directory.Exists(clips[1]) && !button("Next").IsEnabled &&
            ((Slider)editor.FindName("TrackGain0")).Value==0,"Delete opens the next older clip with fresh controls");
        Click(button("Delete")); Click("ConfirmDelete"); Wait();
        loaded(2);
        CheckCount(41,"Editor deletion updates the total after a simultaneous save");
        Check(!Directory.Exists(clips[0]) && !button("Next").IsEnabled,
            "Deleting oldest falls back to the nearest surviving newer clip");
        for (int i=3; i<clips.Length; i++)
        {
            Click(button("Previous"));
            Check(at(i),"Previous moves toward newer clips");
        }
        loaded(41);
        Check(button("Previous").IsEnabled,"A new recording appears after the library refresh");
        Directory.Move(newest,Path.Combine(bin,Path.GetFileName(newest)));
        Click(button("Previous"));
        Check(at(41) && !button("Previous").IsEnabled,"A missing target leaves the current editor intact");
        window.Close();
    }

    static void Exercise(string temp)
    {
        string root = Directory.CreateDirectory(Path.Combine(temp,"Clips")).FullName;
        string bin = Directory.CreateDirectory(Path.Combine(temp,"Bin")).FullName;
        string other = Directory.CreateDirectory(Path.Combine(temp,"Other user data")).FullName;
        string neighbor = Make(other,1);
        string[] clips = Enumerable.Range(0,50).Select(i=>Make(root,i)).ToArray();
        var settings = new Settings { Folder=root };
        var shell = new Shell(settings,true);
        window = shell.Window;
        int moves = 0;
        Action<string> recycle = path =>
        {
            if (Path.GetDirectoryName(path) != root || !clips.Contains(path)) throw new Exception("Out of scope");
            Directory.Move(path, Path.Combine(bin, Path.GetFileName(path)));
            Interlocked.Increment(ref moves);
        };
        shell.Recycle = recycle;
        var sink = new RecycleEvents();
        Check(sink.PreDeleteItem(0,IntPtr.Zero)<0 && sink.PreDeleteItem(0x80,IntPtr.Zero)==0,
            "Windows permanent-delete fallback denied");
        Reject(() => new ClipRemoval(Clip.Load(neighbor),root));
        var original = new ClipRemoval(Clip.Load(clips[49]),root);
        Reject(() => original.Execute(other,recycle));
        Check(original.Tracks == 2 && original.Mp3s == 3,"Count WAV, MP3 and trimmed MP3");
        Check(Trash().Length == 40,"Initial list cap");
        CheckCount(50,"Badge counts all recordings once each, including older clips");

        // A stale row after a folder change forces a refresh. The archive
        // count from the earlier folder must never overwrite the new total.
        settings.Folder = other;
        Click(Trash()[0]);
        CheckCount(1,"Folder change starts a new count");
        settings.Folder = root;
        Click(Trash()[0]);
        settings.Folder = other;
        Click(Trash()[0]);
        bool drained = false;
        window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate { drained = true; }));
        Until(() => drained,"Flush pending count callbacks");
        CheckCount(1,"Ignore pending totals from the previous folder");
        settings.Folder = root;
        Click(Trash()[0]);
        CheckCount(50,"Return to the original collection");

        for (int i=0; i<150; i++)
        {
            Click(Trash()[i%40]);
            Check(Open,"Open confirmation");
            Click("CancelDelete");
            Check(!Open && moves == 0,"Cancelling is harmless");
            CheckCount(50,"Cancel preserves the saved clip count");
        }

        Click(Trash()[0]);
        var note = Path.Combine(clips[49],"other work.txt");
        File.WriteAllText(note,"unrelated");
        Click("ConfirmDelete"); Wait();
        Check(File.Exists(note) && moves == 0,"Unexpected items protected during confirmation");
        Click(Trash()[0]);
        Check(!Open && File.Exists(note),"Cannot remove unrelated files");
        File.Delete(note);

        Click(Trash()[0]);
        File.AppendAllText(Path.Combine(clips[49],"PC audio.mp3"),"updated");
        Click("ConfirmDelete"); Wait();
        Check(moves == 0 && Directory.Exists(clips[49]),"Reject changed clip");

        shell.Recycle = path => { throw new IOException("Simulated unavailable bin"); };
        Click(Trash()[0]); Click("ConfirmDelete"); Wait();
        Check(moves == 0 && Trash().Length == 40 && Directory.Exists(clips[49]),"Failed recycle keeps row");
        CheckCount(50,"Failed deletion preserves the saved clip count");
        shell.Recycle = recycle;

        Click(Trash()[0]);
        Directory.Move(clips[49],Path.Combine(other,"Moved"));
        Click("ConfirmDelete"); Wait();
        Check(moves == 0 && Directory.Exists(clips[48]),"Do not retarget after external move");

        for (int i=48; i>=0; i--)
        {
            var buttons = Trash();
            Check(buttons.Length == Math.Min(40,i+1),"List backfills from older clips");
            Click(buttons[0]); Check(Open,"Confirm selected clip");
            Click("ConfirmDelete");
            Click("ConfirmDelete");
            Wait();
            Check(moves == 49-i && !Directory.Exists(clips[i]),"Repeated click moves selected folder once");
            CheckCount(i,"Total falls on every delete while the list backfills, down to zero");
            Check(((StackPanel)window.FindName("Home")).Visibility==Visibility.Visible,
                "Deleting from Recent clips stays on the list");
            string saved = Path.Combine(bin,Path.GetFileName(clips[i]));
            Check(Directory.GetFiles(saved,"*",SearchOption.AllDirectories).Length == 5,"Keep originals and cuts together");
            Check(Clips.ReadWave(Path.Combine(saved,"Tracks","PC audio.wav"))[0] == 1000+i,"Correct WAV moved");
        }
        Check(Trash().Length == 0 && !Directory.EnumerateDirectories(root).Any(),"Last row clears");
        Check(Directory.Exists(neighbor) && Directory.Exists(Path.Combine(other,"Moved")),"Neighbor folders untouched");
        EditorDelete(shell,root,neighbor,bin);
        window.Close();
    }

    [STAThread]
    static int Main()
    {
        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string temp = Path.Combine(home,"LibraryStress-"+Guid.NewGuid().ToString("N"));
        try
        {
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Exercise(temp);
            Navigate(temp);
            app.Shutdown();
            Console.WriteLine("{0} library and editor checks passed, including archive navigation, delayed Preview cleanup and simulated recycling.",checks);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(temp) && Path.GetDirectoryName(temp) == home.TrimEnd('\\') &&
                Path.GetFileName(temp).StartsWith("LibraryStress-",StringComparison.Ordinal))
                Directory.Delete(temp,true);
        }
    }
}
