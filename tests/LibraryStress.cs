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

    static string Make(string root,int number)
    {
        string folder = Path.Combine(root,"Clip 2000-01-01  00-00-00." + number.ToString("000"));
        string tracks = Directory.CreateDirectory(Path.Combine(folder,"Tracks")).FullName;
        foreach (var name in new[] { "PC audio", "App - Voice" })
        {
            Clips.WriteWave(Path.Combine(tracks,name+".wav"),new short[] { (short)(1000+number),0,1,2 });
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

    static bool Open { get { return ((Grid)window.FindName("DeletePanel")).Visibility == Visibility.Visible; } }
    static void Wait()
    {
        if (!Open) return;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
        int ticks = 0;
        timer.Tick += delegate { if (++ticks > 300 || !Open) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(!Open,"Delete UI timed out");
    }

    static void Reject(Action run)
    {
        try { run(); }
        catch (IOException) { checks++; return; }
        throw new Exception("Expected safe refusal");
    }

    static void Exercise(string temp)
    {
        string root = Directory.CreateDirectory(Path.Combine(temp,"Clips")).FullName;
        string bin = Directory.CreateDirectory(Path.Combine(temp,"Bin")).FullName;
        string other = Directory.CreateDirectory(Path.Combine(temp,"Other user data")).FullName;
        string neighbor = Make(other,1);
        string[] clips = Enumerable.Range(0,50).Select(i=>Make(root,i)).ToArray();
        var shell = new Shell(new Settings { Folder = root },true);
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

        for (int i=0; i<150; i++)
        {
            Click(Trash()[i%40]);
            Check(Open,"Open confirmation");
            Click("CancelDelete");
            Check(!Open && moves == 0,"Cancelling is harmless");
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
            string saved = Path.Combine(bin,Path.GetFileName(clips[i]));
            Check(Directory.GetFiles(saved,"*",SearchOption.AllDirectories).Length == 5,"Keep originals and cuts together");
            Check(Clips.ReadWave(Path.Combine(saved,"Tracks","PC audio.wav"))[0] == 1000+i,"Correct WAV moved");
        }
        Check(Trash().Length == 0 && !Directory.EnumerateDirectories(root).Any(),"Last row clears");
        Check(Directory.Exists(neighbor) && Directory.Exists(Path.Combine(other,"Moved")),"Neighbor folders untouched");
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
            app.Shutdown();
            Console.WriteLine("{0} library checks passed, 150 cancels and 49 double-click deletions using a simulated bin.",checks);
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
