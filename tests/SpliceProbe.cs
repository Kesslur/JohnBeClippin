// Generated stereo WAVs only. No playback, capture devices or recordings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using JohnBeClippin;

internal static class SpliceProbe
{
    // Deliberately misalign every join with the stream and peak cache blocks.
    const int Unit = 2213;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Invalid(Action edit)
    {
        try { edit(); }
        catch (ArgumentException) { return; }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("An out-of-range edit succeeded");
    }

    static short[] Blocks(int first, int count)
    {
        var pcm = new short[count * Unit * 2];
        for (int frame = 0; frame < pcm.Length / 2; frame++)
        {
            pcm[2*frame] = (short)(1000 * (first + frame/Unit));
            pcm[2*frame+1] = (short)(-100 - frame%Unit%739);
        }
        return pcm;
    }

    static short[] Read(Stream stream, int frames)
    {
        using (stream)
        {
            var pcm = new short[frames*2];
            var bytes = new byte[8201];
            int[] sizes = { 1, 3, 257, 4099, 8191, 17 };
            int pos = 0, step = 0;
            Check(stream.Read(bytes,4,0) == 0,"An empty read consumed audio");
            while (pos < frames*4)
            {
                int want = sizes[step++ % sizes.Length];
                bytes[3] = bytes[4+want] = 213;
                int got = stream.Read(bytes,4,want);
                Check(got > 0 && got <= want && got <= frames*4-pos &&
                    bytes[3] == 213 && bytes[4+want] == 213,"Spliced stream length or overrun");
                Buffer.BlockCopy(bytes,4,pcm,pos,got);
                pos += got;
            }
            Check(stream.ReadByte() == -1,"Unexpected frames after the end");
            return pcm;
        }
    }

    static void Match(TrackOverview track, IList<int> order)
    {
        Check(track.Frames == order.Count*Unit,"Incorrect edit duration");
        var pcm = track.ReadCut(0,track.Frames);
        for (int i = 0; i < order.Count; i++)
        {
            // Each block has a distinct level and a second channel that exposes
            // single-frame offsets. Skip only the immediate vicinity of joins.
            for (int f = 100; f < Unit-100; f += 97)
            {
                int p = 2*(i*Unit+f);
                Check(pcm[p] == order[i]*1000 && pcm[p+1] == (order[i] == 0 ? 0 : -100-f%739),
                    "Wrong source or stereo offset after a splice");
            }
        }
    }

    static void Sequence(TrackOverview a, TrackOverview b, string path)
    {
        var first = TrackOverview.Splice(a,a.Frames,Unit,2*Unit,null,0);
        var second = TrackOverview.Splice(first,first.Frames,3*Unit,Unit,null,0);
        var combined = TrackOverview.Splice(second,second.Frames,2*Unit,0,b,b.Frames);
        Match(combined,new[] { 1,4,9,10,5,7,8 });
        Match(first,new[] { 1,4,5,6,7,8 });
        Check(combined.Joins.SequenceEqual(new[] { Unit,2*Unit,4*Unit,5*Unit }),"Shifted join markers");
        var full = Read(combined.FullTrack(),combined.Frames);
        Check(full.SequenceEqual(combined.ReadCut(0,combined.Frames)),"Playback and cut differ");
        foreach (int join in combined.Joins)
        {
            Check(Math.Abs((int)full[2*join-2]) < 200 && Math.Abs((int)full[2*join]) < 200,
                "Discontinuity at splice");
            foreach (int offset in new[] { -43,0,57 })
            {
                int start = join+offset;
                Check(Read(combined.FullTrack(start),combined.Frames-start).SequenceEqual(full.Skip(2*start)),
                    "Starting playback inside a join fade changes the samples");
            }
        }
        var kept = TrackOverview.Slice(combined,combined.Frames,Unit+127,4*Unit);
        Check(kept.ReadCut(0,kept.Frames).SequenceEqual(full.Skip(2*(Unit+127)).Take(8*Unit)),
            "Keep-only selection across both sources");
        var peaks = new int[5];
        using (File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            combined.DetailPeaks(Unit,5*Unit,peaks);
            Check(peaks.SequenceEqual(new[] { 4000,9000,10000,5000,7000 }),"Cached zoom across edits");
        }
    }

    static void Mix(TrackOverview a, TrackOverview b)
    {
        int at = Unit+31, span = b.Frames+1793;
        var original = TrackOverview.Splice(a,a.Frames,at,131,null,span);
        var added = TrackOverview.Splice(null,a.Frames,at,131,b,span);
        var tracks = new[] { original, added };
        int frames = a.Frames-131+span;
        var full = Read(TrackMix.Full(tracks,frames),frames);
        Check(full[2*(at+100)] == 9000 && full[2*(at+span+100)] == 2000,
            "Insert and resume original at the correct frame");
        Check(full.Skip(2*(at+b.Frames)).Take(2*(span-b.Frames)).All(s => s == 0),
            "Uneven insertion must pad to the next join");
        var shorter = TrackOverview.Splice(b,a.Frames,Unit,Unit,null,0);
        Match(shorter,new[] { 9,0,0,0,0,0,0 });
        var silence = TrackOverview.Slice(b,a.Frames,3*Unit,Unit);
        Check(silence.ReadCut(0,Unit).All(s => s == 0) && silence.Peaks.All(p => p == 0),
            "Slice inside silent padding");
        int start = at-27, count = span+635;
        var cut = TrackMix.Cut(tracks,start,count);
        Check(cut.SequenceEqual(full.Skip(2*start).Take(2*count)),"Two-track export offset");
        Check(Read(TrackMix.Preview(tracks,start,count,null),count).SequenceEqual(Clips.Selection(cut,0,count)),
            "Preview and export differ across joins");
    }

    static void Stress(TrackOverview a, TrackOverview b)
    {
        var rng = new Random(34219);
        var order = Enumerable.Range(1,8).ToList();
        var track = a;
        for (int step = 0; step < 160; step++)
        {
            int at = rng.Next(order.Count+1);
            int remove = rng.Next(Math.Min(4,order.Count-at)+1);
            bool insert = remove == 0 || remove == order.Count || rng.Next(2) == 0;
            track = TrackOverview.Splice(track,track.Frames,at*Unit,remove*Unit,insert ? b : null,insert ? b.Frames : 0);
            order.RemoveRange(at,remove);
            if (insert) order.InsertRange(at,new[] { 9,10 });
            Match(track,order);
        }
    }

    [MTAThread]
    static int Main()
    {
        string folder = Path.Combine(Path.GetTempPath(),"Splice-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder,"Original.wav"), other = Path.Combine(folder,"Insert.wav");
        try
        {
            var original = Blocks(1,8);
            Clips.WriteWave(path,original);
            Clips.WriteWave(other,Blocks(9,2));
            var before = File.ReadAllBytes(path);
            var a = new TrackOverview(path,CancellationToken.None);
            var b = new TrackOverview(other,CancellationToken.None,true);
            File.Delete(other); // The import should remain usable from the decoded snapshot.
            Sequence(a,b,path);
            Mix(a,b);
            Stress(a,b);
            Invalid(() => TrackOverview.Splice(a,a.Frames,0,a.Frames,null,0));
            Invalid(() => TrackOverview.Splice(a,a.Frames,-1,1,null,0));
            Invalid(() => TrackOverview.Splice(a,a.Frames,a.Frames,1,null,0));
            Invalid(() => TrackOverview.Splice(a,a.Frames,0,0,null,TrackOverview.ImportLimit));
            Invalid(() => TrackOverview.Slice(a,a.Frames,0,0));
            Invalid(() => TrackOverview.Slice(a,a.Frames,1,Int32.MaxValue));
            Check(before.SequenceEqual(File.ReadAllBytes(path)) && a.ReadCut(0,a.Frames).SequenceEqual(original),
                "Original changed after editing");
            var edited = TrackOverview.Splice(a,a.Frames,Unit,1,null,0);
            File.SetLastWriteTimeUtc(path,File.GetLastWriteTimeUtc(path).AddMinutes(-5));
            Invalid(() => edited.ReadCut(0,Unit));
            Console.WriteLine("Splicing passed repeated cuts, inserts, fades, zoom, two-track previews, padding, stale files and 160 randomized edits.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            File.Delete(path);
            File.Delete(other);
            Directory.Delete(folder);
        }
    }
}
