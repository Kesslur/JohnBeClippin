// Synthetic stereo only. No devices, user settings, UI or disk audio.
using System;
using JohnBeClippin;

internal static class MicGateProbe
{
    const int Packet = History.Rate / 100;
    static long Stamp(long frame)
    {
        return (frame * 10000000L + History.Rate / 2) / History.Rate;
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
    }

    static short[] Stereo()
    {
        var data = new short[Packet * 2];
        for (int f = 0; f < Packet; ++f)
        {
            data[f * 2] = (short)(f + 500);
            data[f * 2 + 1] = (short)(-f - 1200);
        }
        return data;
    }

    static void Delayed()
    {
        var mic = new Channel(-1, "Mic", null, 2, () => false);
        var data = Stereo();
        long first = History.Now + Packet;
        // Two complete presses within one late packet. The 3-frame gap is
        // much shorter than the jitter tolerance and must stay silent.
        mic.ObserveGate(true, first + 84);
        mic.ObserveGate(false, first + 317);
        mic.ObserveGate(true, first + 320);
        mic.ObserveGate(false, first + 439);
        var save = mic.Buffer.Reserve(first, Packet);
        mic.Accept(Stamp(first), data, Packet);
        mic.Accept(Stamp(first), data, Packet);
        var result = save();
        Check(result != null && !mic.Speaking, "Release discarded a delayed packet");
        for (int i = 0; i < Packet * 2; i++)
        {
            int f = i / 2;
            bool heard = (f >= 84 && f < 317) || (f >= 320 && f < 439);
            Check(result[i] == (heard ? data[i] : 0), "Incorrect boundary at sample " + i);
        }
        var replacement = new Channel(-1, "Mic", null, 2, () => false, mic.Buffer);
        replacement.Accept(Stamp(first + Packet), data, Packet);
        Check(replacement.Buffer.Read(first, Packet)[168] == data[168] &&
              !replacement.Buffer.HasSignal(first + Packet), "Input change lost audio or reopened a closed hold");
        var active = new Channel(-1, "Mic", null, 2, () => true);
        active.Accept(Stamp(History.Now + 60 * History.Rate), data, Packet);
        Check(active.Speaking && !active.Buffer.HasSignal(0), "Future packet passed a measured hold");
    }

    static void Silent()
    {
        using (var recorder = new Recorder(2) { Paused = false, MicMode = 2 })
        {
            long now = History.Now;
            recorder.Since = now - History.Rate;
            var mic = recorder.Mic = new Channel(-1, "Mic", null, 2, () => false);
            mic.ObserveGate(true, now - History.Rate * 3);
            mic.ObserveGate(false, now - History.Rate * 2);
            Check(!recorder.Mark().MicHeld, "Expired hold reported in current replay");
            mic.ObserveGate(true, now - Packet);
            mic.ObserveGate(false, now);
            var take = recorder.Mark();
            Check(take.MicHeld && take.Read(mic) == null, "Missing silence diagnostic");
            recorder.MicMode = 1;
            Check(!recorder.Mark().MicHeld, "Open mic reported a shortcut");
        }
    }

    static void Stress()
    {
        var random = new Random(202610);
        var mic = new Channel(-1, "Mic", null, 2, () => false);
        var data = Stereo();
        long at = History.Now + 1;
        const int batch = 8 * Packet;
        var expected = new bool[batch];
        for (int n = 0; n < 2500; ++n, at += batch)
        {
            Array.Clear(expected, 0, batch);
            for (int i = random.Next(Packet); i < batch; i += random.Next(1, Packet))
            {
                int end = Math.Min(batch, i + random.Next(1, 3 * Packet));
                mic.ObserveGate(true, at + i);
                mic.ObserveGate(false, at + end);
                for (; i < end; ++i) expected[i] = true;
            }
            for (int p = 0; p < batch; p += Packet)
            {
                mic.Accept(Stamp(at + p), data, Packet);
                if (random.Next(5) == 0) mic.Accept(Stamp(at + p), data, Packet);
            }
            var output = mic.Buffer.Read(at, batch);
            for (int i = 0; i < batch * 2; ++i)
                if (output[i] != (expected[i/2] ? data[i % data.Length] : 0))
                    throw new Exception("Wrong gated stereo sample in batch " + n + " at " + i);
        }
    }

    public static int Main()
    {
        try
        {
            Delayed();
            Silent();
            Stress();
            Console.WriteLine("PASS mic boundaries, late saves, silent holds and 20,000 delayed packets plus retries.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
