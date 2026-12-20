// Generated stereo fixtures only. No devices or user recordings.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using JohnBeClippin;

internal static class TrackGainStress
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static short[] Compare(TrackOverview[] tracks, int frames, params int[] db)
    {
        var levels = db.Select(d => new ClipGain { Decibels = d }).ToArray();
        var bytes = new byte[frames*4];
        using (var stream = TrackMix.Full(tracks,frames,levels))
        {
            int pos = 0;
            while (pos < bytes.Length)
            {
                int n = stream.Read(bytes,pos,Math.Min(8191,bytes.Length-pos));
                Check(n > 0,"Early EOF during playback");
                pos += n;
            }
            Check(stream.ReadByte() == -1,"Unexpected samples after the last frame");
        }
        var pcm = new short[frames*2];
        Buffer.BlockCopy(bytes,0,pcm,0,bytes.Length);
        Check(TrackMix.Cut(tracks,0,frames,db).SequenceEqual(pcm),"Full and cut gain disagree");
        const int start = 4093;
        if (frames > start)
            Check(TrackMix.Cut(tracks,start,frames-start,db).SequenceEqual(pcm.Skip(2*start)),
                "A nonzero trim offset changed the mix");
        return pcm;
    }

    static void Stereo(TrackOverview[] tracks, short[] a, short[] b)
    {
        int frames = a.Length/2;
        Check(Compare(tracks,frames,0,0).SequenceEqual(TrackMix.Cut(tracks,0,frames)),
            "Unity changed the original mix");
        for (int db = -24; db <= 24; db++)
        {
            var pcm = Compare(tracks,frames,db,-db);
            var solo = Compare(new[] { tracks[1] },frames,-db);
            Check(TrackMix.Cut(new[] { tracks[1], tracks[0] },0,frames,new[] { -db,db }).SequenceEqual(pcm),
                "Lane order changed the mix");
            double scale = Math.Pow(10,db/20.0);
            for (int i = 0; i < pcm.Length; i++)
            {
                double other = i < b.Length ? b[i]/scale : 0;
                Check(Math.Abs(pcm[i] - (a[i]*scale + other)) <= 1.01,"Independent gain or stereo alignment");
                Check(Math.Abs(solo[i] - other) <= 1,"Solo gain or silent padding");
            }
        }
        Check(tracks[0].ReadCut(0,frames).SequenceEqual(a) &&
            tracks[1].ReadCut(0,b.Length/2).SequenceEqual(b),"Source samples changed");
    }

    static void Live(TrackOverview[] tracks, bool preview)
    {
        var levels = new[] { new ClipGain(), new ClipGain() };
        var block = new byte[1024];
        using (var stream = preview ? TrackMix.Preview(tracks,137,History.Rate*3-137,levels) :
            TrackMix.Full(tracks,History.Rate*3,levels))
        {
            for (int step = 0; step < 500; step++)
            {
                levels[0].Decibels = step < 300 ? (step*17)%49-24 : step < 400 ? -12 : 0;
                levels[1].Decibels = step < 300 ? (step*29)%49-24 : step < 400 ? 12 : 0;
                Check(stream.Read(block,0,block.Length) == block.Length,"Live mix truncated");
                int l = BitConverter.ToInt16(block,block.Length-4), r = BitConverter.ToInt16(block,block.Length-2);
                Check(l > 0 && l <= 7925 && r < 0 && r >= -7925,"Polarity or bounds during changes");
                if (step == 399) Check(Math.Abs(l-126)<=1 && Math.Abs(r+1991)<=1,"Live gains failed to settle");
                if (step == 499) Check(l == 500 && r == -500,"Live gains failed to reset");
            }
        }
    }

    [MTAThread]
    static int Main()
    {
        var folder = Path.Combine(Path.GetTempPath(),"TrackGain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Func<string,short[],TrackOverview> fixture = (file,samples) =>
            {
                string path = Path.Combine(folder,file+".wav");
                Clips.WriteWave(path,samples);
                return new TrackOverview(path,CancellationToken.None);
            };
            var rng = new Random(72139);
            var a = new short[8197*2];
            var b = new short[4111*2];
            for (int i = 0; i < a.Length; i++) a[i] = (short)rng.Next(-800,801);
            for (int i = 0; i < b.Length; i++) b[i] = (short)rng.Next(-800,801);
            Stereo(new[] { fixture("Discord",a),fixture("Mic",b) },a,b);
            var loud = fixture("Peak",new short[] { 32767,-32768,32767,-32768 });
            Check(Compare(new[] { loud },2,0)[1] == -32768,"Unity altered a full-scale peak");
            foreach (int count in new[] { 1,16 })
            {
                var peaks = Compare(Enumerable.Repeat(loud,count).ToArray(),2,Enumerable.Repeat(24,count).ToArray());
                Check(peaks[0] > 23000 && peaks[1] < -23000,"Boosted peaks wrapped");
            }
            var left = new short[History.Rate*6];
            var right = new short[left.Length];
            for (int i = 0; i < left.Length; i += 2) { left[i] = 500; right[i+1] = -500; }
            var live = new[] { fixture("Left",left),fixture("Right",right) };
            Live(live,false);
            Live(live,true);
            // Boosted audio must cancel in the mixer before any limiting.
            var inverse = fixture("Inverse",new short[] { -32767,32767,-32767,32767 });
            var residual = Compare(new[] { loud,inverse },2,24,24);
            Check(residual[0] == 0 && residual[1] == -16,"A lane clipped before summing");
            Console.WriteLine("Track gain passed 49 stereo balances, solo, uneven lengths, 16-track overload, cancellation and 500 live changes each in Play and Preview.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            foreach (var file in Directory.GetFiles(folder,"*.wav")) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
