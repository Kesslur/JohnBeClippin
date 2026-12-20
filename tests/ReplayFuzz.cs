// Seeded synthetic packets only. No devices, UI, user clips or file I/O.
using System;
using System.Collections.Generic;
using JohnBeClippin;

internal static class ReplayFuzz
{
    const int Rate = History.Rate;
    const long Origin = Rate * 86400L * 180 + 4299;
    const int Seed = 173029;

    static long Stamp(int pos)
    {
        return ((Origin + pos) * 10000000L + Rate/2) / Rate;
    }

    static void Verify(short[] data, short[] expected, int start, int frames, string scenario)
    {
        if (data != null && data.Length != frames*2) throw new Exception(scenario + " changed length");
        for (int i = 0; i < frames*2; i++)
        {
            int want = expected[start*2+i];
            int actual = data == null ? 0 : data[i];
            if (want != actual)
                throw new Exception(String.Format("{0}, frame {1} side {2}: wanted {3}, got {4}",
                    scenario,start+i/2,i%2,want,actual));
        }
    }

    static void Retransmission()
    {
        // Two 1 ms packets, then an old retry. A fully stale packet is
        // not timestamp jitter and must not displace the new samples.
        var h = new History(1,Origin);
        const int size = Rate/1000;
        var packet = new short[size*2];
        var expected = new short[size*6];
        foreach (int slot in new[] { 0, 1, 0, 2 })
        {
            for (int i = 0; i < packet.Length; i++)
                packet[i] = (short)(1000 + slot*100 + i);
            Array.Copy(packet,0,expected,slot*packet.Length,packet.Length);
            h.Append(Stamp(slot*size),packet,size);
        }
        Verify(h.Read(Origin,3*size),expected,0,3*size,"Reordered short packets");
    }

    static void SilenceTail()
    {
        // The last audible frame need not be the end of its 10 ms bin.
        // A nearly empty clip should not display 'Mic in replay' if only
        // silence or sample-rate-converter dither remains.
        var h = new History(1,Origin);
        var packet = new short[96*2];
        packet[3] = Int16.MinValue;
        packet[17] = -2;
        h.Append(Stamp(0),packet,96);
        if (!h.HasSignal(Origin+1) || h.HasSignal(Origin+2))
            throw new Exception("The microphone badge outlived the last audible sample");
        var pending = h.Reserve(Origin,96);
        h.Resize(4,Origin+3*Rate);
        if (h.HasSignal(Origin)) throw new Exception("Growing a silent buffer revived an expired signal");
        Verify(pending(),packet,0,96,"Pending mark after idle resize");
    }

    // Compare an unbounded flat PCM recording with a ring driven by
    // partial holds, delayed deliveries, overlapping marks, and resizes.
    static void GatedReplay()
    {
        var rng = new Random(Seed);
        const int total = 60 * Rate;
        var reference = new short[2*total];
        var h = new History(1,Origin);
        var mic = new Channel(-1,"Synthetic",null,1,() => false,h);
        var samples = new short[2*1024];
        var marks = new List<Action>();
        int at = 0, seconds = 1, floor = 0, packets = 0, holds = 0, saves = 0, resizes = 0;
        while (at < total)
        {
            int stop = Math.Min(total,at+rng.Next(1300,5500));
            // Some windows are wholly silent. Otherwise insert one or
            // more holds, separated by gaps as short as one sample.
            if (rng.Next(5) != 0)
            {
                for (int i = at+rng.Next(60); i < stop; i += rng.Next(1,100))
                {
                    int end = Math.Min(stop,i+rng.Next(1,1750));
                    mic.ObserveGate(true,Origin+i);
                    mic.ObserveGate(false,Origin+end);
                    holds++;
                    for (; i < end; i++)
                    {
                        reference[2*i] = Left(i);
                        reference[2*i+1] = Right(i);
                    }
                }
            }
            // Reserve before any packets for this batch arrive. Delay
            // the copy long enough to evict and reuse marked pages.
            floor = Math.Max(floor,stop-seconds*Rate);
            if (rng.Next(7) == 0)
            {
                int first = floor, length = stop - first;
                var read = h.Reserve(Origin+first,length);
                marks.Add(() => Verify(read(),reference,first,length,"Pending hotkey"));
                saves++;
            }
            while (at < stop)
            {
                int count = Math.Min(stop-at,rng.Next(1,1025));
                for (int i = 0; i < count; i++)
                {
                    samples[2*i] = Left(at+i);
                    samples[2*i+1] = Right(at+i);
                }
                mic.Accept(Stamp(at),samples,count);
                if (rng.Next(4)==0) mic.Accept(Stamp(at),samples,count);
                at += count;
                packets++;
            }
            if (rng.Next(5) == 0)
            {
                seconds = rng.Next(1,5);
                floor = Math.Max(floor,at-seconds*Rate);
                h.Resize(seconds,Origin+at);
                resizes++;
            }
            if (marks.Count > 8)
            {
                int index = rng.Next(marks.Count);
                marks[index]();
                marks.RemoveAt(index);
            }
            int n = rng.Next(1,Math.Min(at-floor,6500)+1);
            int start = rng.Next(floor,at-n+1);
            Verify(h.Read(Origin+start,n),reference,start,n,"Live PCM");
            // Vary the bar count across and below the 10 ms peak cache's
            // native bin width. Test both channels against raw samples.
            var bars = new int[rng.Next(1,200)];
            var expected = new int[bars.Length];
            h.Peaks(Origin+start,n,bars);
            for (int i = 0; i < n; i++)
            {
                int bin = i * bars.Length / n;
                int peak = Math.Max(Math.Abs((int)reference[(start+i)*2]),
                                    Math.Abs((int)reference[(start+i)*2+1]));
                expected[bin] = Math.Max(peak,expected[bin]);
            }
            for (int i = 0; i < bars.Length; ++i)
                if (expected[i] != bars[i]) throw new Exception("Incorrect peak in range starting " + start);
        }
        foreach (var verify in marks) verify();
        Console.WriteLine("Seed {0}: {1} packets, {2} holds, {3} deferred saves, {4} resizes",
            Seed,packets,holds,saves,resizes);
    }

    static short Left(int frame) { return (short)(10 + (frame*17)%32000); }
    static short Right(int frame) { return (short)(-10 - (frame*37)%32759); }

    static int Main()
    {
        int failures=0;
        foreach (var test in new Action[] { Retransmission, SilenceTail, GatedReplay })
        {
            try { test(); Console.WriteLine("PASS " + test.Method.Name); }
            catch (Exception e) { failures++; Console.Error.WriteLine("FAIL {0}: {1}",test.Method.Name,e); }
        }
        return failures == 0 ? 0 : 1;
    }
}
