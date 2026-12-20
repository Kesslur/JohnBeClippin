// Multiple workers hitting the same timestamp, with the library refreshing
// concurrently. Synthetic PCM only. No Windows audio devices or user folders.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JohnBeClippin;

internal static class SaveStress
{
    static Take Sample(int i)
    {
        var pc = new Channel(-2, "PC audio", null, 2, null);
        var app = new Channel(1,"Voice",null,2,null);
        long start = History.Now + 44100;
        var pcm = Enumerable.Repeat((short)(500 + i),8820).ToArray();
        long stamp = (start * 10000000L + 22050) / 44100;
        pc.Buffer.Append(stamp,pcm,4410);
        app.Buffer.Append(stamp,pcm,4410);
        return new Take { First = start, Frames = 4410, Time = new DateTime(2026,1,1,12,34,56),
            Pc = pc, Apps = new[] { app } };
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
    }

    static int Main()
    {
        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string root = Path.Combine(home,"SaveStress-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            int partial = 0, complete = 0, failed = 0, scans = 0;
            const int batch = 8, rounds = 6;
            string failure = null;
            for (int n = 0; n < rounds; n++)
            {
                using (var ready = new Barrier(batch))
                {
                    var jobs = Enumerable.Range(n*batch,batch).Select(id => Task.Factory.StartNew(delegate
                    {
                        var take = Sample(id);
                        ready.SignalAndWait();
                        try
                        {
                            var clip = Clips.Save(take,root);
                            Check(clip.Warning == null,clip.Warning);
                            Check(Clips.ReadWave(clip.Tracks[0]).All(x => x == 500+id), "Wrong clip content");
                            Interlocked.Increment(ref complete);
                        }
                        catch (Exception e)
                        {
                            Interlocked.Increment(ref failed);
                            Interlocked.CompareExchange(ref failure,e.Message,null);
                        }
                    },TaskCreationOptions.LongRunning)).ToArray();
                    while (!Task.WaitAll(jobs,5))
                    {
                        ++scans;
                        foreach (var c in Clip.Recent(root))
                            if (c.Tracks.Length != 2 || !File.Exists(c.MainMp3) ||
                                !File.Exists(Path.Combine(c.Folder,"App - Voice.mp3"))) partial++;
                    }
                }
            }
            Console.WriteLine("{0}/{1} concurrent saves succeeded, {2} failed. {3} incomplete entries in {4} scans.",
                complete,batch*rounds,failed,partial,scans);
            if (failure != null) Console.WriteLine("First error: "+failure);
            for (int j = 0; j < 50; j++)
                Directory.CreateDirectory(Path.Combine(root,"Clip 2030-01-02  02-03-04."+j.ToString("000")));
            var recent = Clip.Recent(root);
            Console.WriteLine("{0} valid clips found behind 50 incomplete folders.",recent.Length);
            Check(failed == 0 && complete == batch*rounds,"Each save must succeed");
            Check(partial == 0,"Only finished clips should be visible");
            Check(recent.Length == 40 && recent.Select(c=>c.Folder).Distinct().Count()==40,"40 most recent valid clips");
            Check(Directory.GetDirectories(root).Length == batch*rounds+50,"No abandoned temporary folders");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && Path.GetDirectoryName(root)==home.TrimEnd('\\') &&
                Path.GetFileName(root).StartsWith("SaveStress-",StringComparison.Ordinal))
                Directory.Delete(root,true);
        }
    }
}
