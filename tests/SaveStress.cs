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

    // Exercise the complete five-minute save with synthetic impulses and
    // silence. Read the WAV endpoints directly so the test never allocates
    // another full-length stereo buffer for verification.
    static void FiveMinuteSave(string root)
    {
        const int frames = 300 * History.Rate;
        long first = History.Now + History.Rate;
        var pc = new Channel(-2,"PC audio",null,300,null);
        var mic = new Channel(-1,"Microphone",null,300,null);
        var discord = new Channel(1,"Discord",null,300,null);
        var take = new Take { Pc = pc, Mic = mic, Apps = new[] { discord },
            First = first, Frames = frames, Time = new DateTime(2026,2,1) };
        int level = 0;
        foreach (var channel in new[] { pc,mic,discord })
        {
            level += 1000;
            var marker = new short[] { (short)level,(short)-level };
            channel.Buffer.Append((first*10000000L+22050)/History.Rate,marker,1);
            channel.Buffer.Append(((first+frames-1)*10000000L+22050)/History.Rate,marker,1);
            take.Reserve(channel);
        }
        var clip = Clips.Save(take,root);
        Check(clip.Warning==null && clip.Tracks.Length==4,"Complete five-minute recording");
        foreach (var path in clip.Tracks)
        {
            var name = Clip.FileName(path);
            int expected = name=="PC audio" ? 1000 : name=="Microphone" ? 2000 : 3000;
            using (var file = new BinaryReader(File.OpenRead(path)))
            {
                Check(Clips.ValidateWave(file)==frames*4,"WAV size " + name);
                Check(file.ReadInt16()==expected && file.ReadInt16()==-expected,"Start " + name);
                file.BaseStream.Seek(44+frames*2,SeekOrigin.Begin);
                Check(file.ReadInt32()==0,"Silent middle " + name);
                file.BaseStream.Seek(-4,SeekOrigin.End);
                Check(file.ReadInt16()==expected && file.ReadInt16()==-expected,"End " + name);
            }
            long bytes = new FileInfo(Path.Combine(clip.Folder,name+".mp3")).Length;
            Check(bytes > 95000 && bytes < 101000,"Soundboard MP3 " + name);
        }
        Console.WriteLine("Saved five minutes of PC, mic, full mix and app audio. Four WAVs and four MP3s verified.");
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
            FiveMinuteSave(root);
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
