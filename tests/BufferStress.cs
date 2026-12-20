// Synthetic stereo only. No audio devices are opened and nothing is saved.
using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JohnBeClippin;

internal static class BufferStress
{
    const int Rate = History.Rate;
    const int Packet = Rate / 100;
    const long Origin = 137L * 86400 * Rate + 127;
    static int failed;

    static long Stamp(long frame)
    {
        return (frame * 10000000L + Rate / 2) / Rate;
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
    }

    static short[] Stereo(int frames, int value)
    {
        var data = new short[2 * frames];
        for (int i = 0; i < frames; ++i)
        {
            data[i*2] = (short)value;
            data[i*2+1] = (short)-value;
        }
        return data;
    }

    static void Test(string label, Action run)
    {
        var sw = Stopwatch.StartNew();
        try { run(); Console.WriteLine("PASS {0} ({1} ms)",label,sw.ElapsedMilliseconds); }
        catch (Exception e) { failed++; Console.Error.WriteLine("FAIL {0}: {1}",label,e.GetBaseException().Message); }
    }

    static void GrowAfterSilence()
    {
        var h = new History(1,Origin);
        h.Append(Stamp(Origin),Stereo(Packet,1000),Packet);
        h.Resize(120,Origin+60*Rate);
        var bars = new int[119];
        h.Peaks(Origin,60*Rate,bars);
        Check(bars.All(x => x == 0) && h.Read(Origin,Packet).All(x => x == 0),
            "Expanding a one-second history restored expired sound after 60 s of silence");
    }

    static void ShortWindow()
    {
        var h = new History(1,Origin);
        h.Append(Stamp(Origin),Stereo(Rate,1000),Rate);
        var bars = new int[119];
        h.Peaks(Origin,Rate,bars);
        Check(bars.All(x => x == 1000),bars.Count(x => x == 0) + " false silent bars in a constant tone");
        h.Append(Stamp(Origin+Rate),Stereo(1,2000),1);
        Array.Clear(bars,0,bars.Length);
        h.Peaks(Origin+Rate+1,Rate,bars);
        Check(bars.All(x => x == 0),"Peak from before the requested window");
    }

    static void FiveMinutes()
    {
        const int seconds = 300;
        var h = new History(seconds,Origin);
        // Each second carries a distinct stereo marker. Include enough audio
        // on both sides to wrap the ring and overwrite the oldest marked page.
        var block = new short[Rate*2];
        for (int s=0; s<seconds+2; s++)
        {
            for (int i=0; i<block.Length; i+=2)
            {
                block[i] = (short)(100+s);
                block[i+1] = (short)(-100-s);
            }
            h.Append(Stamp(Origin+(long)s*Rate),block,Rate);
        }
        long first = Origin+2*Rate;
        var bars = new int[seconds];
        h.Peaks(first,seconds*Rate,bars);
        for (int s=0; s<seconds; s++)
            Check(bars[s] == 102+s,"Incorrect peak at replay second "+s);
        var snapshot = h.Reserve(first,seconds*Rate);
        h.Append(Stamp(first+seconds*Rate),Stereo(2*Rate,19000),2*Rate);
        var data = snapshot();
        Check(data != null && data.Length == seconds*Rate*2,"Five-minute snapshot has the wrong length");
        for (int f=0; f<seconds*Rate; f++)
        {
            int marker = 102+f/Rate;
            if (data[f*2] != marker || data[f*2+1] != -marker)
                throw new Exception("Five-minute stereo mismatch at frame "+f);
        }
    }

    static void PendingTake()
    {
        // Supply five seconds of prehistory without sleeping or starting WASAPI.
        using (var r = new Recorder(5))
        {
            r.Paused = false;
            r.Pc = new Channel(-2,"Synthetic",null,5,null);
            long end = History.Now;
            r.Since = end - 6*Rate;
            var h = new History(5,r.Since);
            typeof(Channel).GetField("Buffer",BindingFlags.Instance|BindingFlags.Public).SetValue(r.Pc,h);
            h.Append(Stamp(r.Since),Stereo(6*Rate,1000),6*Rate);
            var take = r.Mark();
            long cutoff = take.First + take.Frames;
            r.SetDuration(1);
            // The final driver packet arrives between the hotkey and the save.
            int late = checked((int)(cutoff-end));
            if (late > 0) h.Append(Stamp(end),Stereo(late,1000),late);
            h.Append(Stamp(cutoff),Stereo(Packet,24000),Packet);
            var data = take.Read(take.Pc);
            Check(data != null && data.SequenceEqual(Stereo(5*Rate,1000)),
                "Changing the duration before export damaged a previously marked five-second take");
        }
    }

    static void Overlap()
    {
        var h = new History(1,Origin);
        const int front = Rate-Rate/5;
        h.Append(Stamp(Origin),Stereo(front,3000),front);
        var a = h.Reserve(Origin,Rate);
        var b = h.Reserve(Origin+Packet,Rate-Packet);
        h.Append(Stamp(Origin+front),Stereo(Rate-front,3000),Rate-front);
        h.Append(Stamp(Origin+Rate),Stereo(3*Rate,7000),3*Rate);
        Check(b().SequenceEqual(Stereo(Rate-Packet,3000)) && a().SequenceEqual(Stereo(Rate,3000)),
            "Overlapping delayed saves lost packets after the ring wrapped");
        Check(h.Read(Origin+3*Rate,Rate).SequenceEqual(Stereo(Rate,7000)),"Late export damaged current audio");
    }

    static void Simulate()
    {
        const int packets = 30000;
        var rng = new Random(22106);
        var h = new History(1,Origin);
        var reference = new short[packets];
        var audio = new short[Packet*2];
        int oldest = 0, seconds = 1;
        bool consecutive = false;
        for (int p = 0; p < packets; p++)
        {
            if (p > 0 && p % 25 == 0)
            {
                seconds = p < 5000 ? 1 : rng.Next(1,History.MaxSeconds+1);
                h.Resize(seconds,Origin+(long)p*Packet);
                oldest = Math.Max(oldest,p-seconds*100);
            }
            bool missing = rng.Next(9) == 0 || p%4000 < 130;
            if (!missing)
            {
                short value = reference[p] = (short)(p%25000+300);
                for (int j = 0; j < Packet; j++)
                {
                    audio[2*j] = (short)(value+j);
                    audio[2*j+1] = (short)(-value-j);
                }
                long t = Origin + (long)p*Packet + (consecutive ? rng.Next(-30,31) : 0);
                h.Append(Stamp(t),audio,Packet);
                if (p%97 == 0) h.Append(Stamp(t),audio,Packet);
            }
            consecutive = !missing;
            oldest = Math.Max(oldest,p+1-seconds*100);
            if (p%13 != 0) continue;
            int at = rng.Next(oldest,p+1)*Packet + rng.Next(Packet);
            int n = Math.Min(rng.Next(1,3000),(p+1)*Packet-at);
            var data = h.Read(Origin+at,n);
            for (int j = 0; j < n; j++)
            {
                int v = reference[(at+j)/Packet];
                if (v != 0) v += (at+j)%Packet;
                if (data[j*2] != v || data[j*2+1] != -v)
                    throw new Exception("Stereo drift at frame " + (at+j) + " after packet " + p);
            }
        }
    }

    static void Contention()
    {
        const int chunk = Rate / 20;
        var h = new History(2,Origin);
        h.Append(Stamp(Origin),Stereo(chunk,100),chunk);
        // In each round, race appending the next block, resizing the history
        // and reading the previous one. The expected samples never depend on order.
        using (var gate = new Barrier(3))
        {
            Action<int> worker = delegate(int role)
            {
                for (int k = 1; k <= 600; ++k)
                {
                    long pos = Origin+(long)k*chunk;
                    if (role == 0) h.Append(Stamp(pos),Stereo(chunk,k+100),chunk);
                    else if (role == 1) h.Resize(1+k%7,pos);
                    else
                    {
                        var data = h.Read(pos-chunk,chunk);
                        for (int j = 0; j < chunk; ++j)
                            if (data[2*j] != k+99 || data[2*j+1] != -k-99)
                                throw new Exception("Torn snapshot in round " + k);
                    }
                    Check(gate.SignalAndWait(3000),"Parallel replay operation timed out");
                }
            };
            Task.WaitAll(Enumerable.Range(0,3).Select(role =>
                Task.Factory.StartNew(() => worker(role),TaskCreationOptions.LongRunning)).ToArray());
        }
    }

    public static int Main()
    {
        Test("Expand after idle",GrowAfterSilence);
        Test("One-second waveform",ShortWindow);
        Test("Five-minute stereo replay with ring wrap and delayed snapshot",FiveMinutes);
        Test("Shorten during a pending save",PendingTake);
        Test("Overlapping delayed saves across wraps",Overlap);
        Test("300 s stereo simulation, 30,000 packet slots, gaps, jitter, repeats and 1,199 resizes",Simulate);
        Test("600 concurrent write / resize / read rounds",Contention);
        return failed == 0 ? 0 : 1;
    }
}
