// Hardware smoke test. Two child processes play different, quiet stereo tones
// simultaneously. Only their streams are checked in memory. No microphone or files.
using System;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Threading;

namespace JohnBeClippin
{
    internal static class WasapiProbe
    {
        static MemoryStream Tone(int left, int right)
        {
            var data = new MemoryStream();
            var writer = new BinaryWriter(data);
            const int n = 44100 / 2;
            writer.Write(0x46464952); writer.Write(36 + n * 4);
            writer.Write(0x45564157); writer.Write(0x20746D66); writer.Write(16);
            writer.Write((short)1); writer.Write((short)2);
            writer.Write(44100); writer.Write(176400);
            writer.Write((short)4); writer.Write((short)16);
            writer.Write(0x61746164); writer.Write(n * 4);
            for (int i = 0; i < n; ++i)
            {
                double gain = 128 * Math.Min(1, Math.Min(i, n - i) / 500.0);
                writer.Write((short)(gain * Math.Sin(i * 2 * Math.PI * left / 44100)));
                writer.Write((short)(gain * Math.Sin(i * 2 * Math.PI * right / 44100)));
            }
            data.Position = 0;
            return data;
        }

        sealed class Track : IDisposable
        {
            readonly int hzLeft, hzRight;
            readonly Process child;
            readonly Thread worker;
            readonly ManualResetEvent ready = new ManualResetEvent(false), stop = new ManualResetEvent(false);
            int frames, left, right, lastLeft, lastRight;
            long worstLag;
            Exception failure;

            public Track(int hzLeft, int hzRight)
            {
                this.hzLeft = hzLeft;
                this.hzRight = hzRight;
                child = Process.Start(new ProcessStartInfo(typeof(WasapiProbe).Assembly.Location,
                    "--tone " + hzLeft + " " + hzRight)
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true });
                worker = new Thread(Record) { IsBackground = true };
                worker.Start();
            }

            void Record()
            {
                try { Wasapi.Run(child.Id, null, stop, CheckPacket, () => ready.Set()); }
                catch (Exception ex) { failure = ex; ready.Set(); }
            }

            void CheckPacket(long qpc, short[] pcm, int n)
            {
                long now = (long)(Stopwatch.GetTimestamp() * (10000000.0 / Stopwatch.Frequency));
                worstLag = Math.Max(worstLag, Math.Abs(now - qpc));
                frames += n;
                for (int i = 0; i < n; ++i)
                {
                    int l = pcm[2 * i], r = pcm[2 * i + 1];
                    if (l > 3 && lastLeft < 0) ++left;
                    if (r > 3 && lastRight < 0) ++right;
                    if (Math.Abs(l) > 3) lastLeft = l;
                    if (Math.Abs(r) > 3) lastRight = r;
                }
            }

            public void WaitReady()
            {
                if (!ready.WaitOne(12000)) throw new TimeoutException("Startup timed out");
                if (failure != null) throw failure;
            }
            public void Play() { child.StandardInput.WriteLine("play"); }
            public void Verify()
            {
                if (!child.WaitForExit(5000) || child.ExitCode != 0) throw new Exception("Tone playback failed");
                stop.Set();
                if (!worker.Join(2000)) throw new TimeoutException("Shutdown timed out");
                if (failure != null) throw failure;
                Console.WriteLine("PID {0}: {1} frames, max lag {2:F2} ms, L {3}/{4} cycles, R {5}/{6} cycles",
                    child.Id, frames, worstLag / 10000.0, left, hzLeft / 2, right, hzRight / 2);
                if (Math.Abs(left - hzLeft / 2) > hzLeft / 25 || Math.Abs(right - hzRight / 2) > hzRight / 25 ||
                    worstLag > 2000000)
                    throw new Exception("Isolated stereo tone or timestamp mismatch");
            }
            public void Dispose()
            {
                child.StandardInput.Close();
                stop.Set();
                if (worker.Join(2000)) { stop.Dispose(); ready.Dispose(); }
                child.Dispose();
            }
        }

        [MTAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "--idle")
                {
                    using (var own = Process.GetCurrentProcess())
                    using (var stop = new ManualResetEvent(false))
                    {
                        long packets = 0, nonzero = 0, audible = 0;
                        int peak = 0;
                        int collections = GC.CollectionCount(0);
                        TimeSpan start = own.TotalProcessorTime;
                        var elapsed = Stopwatch.StartNew();
                        Wasapi.Run(own.Id, null, stop, (qpc, pcm, n) =>
                        {
                            ++packets;
                            for (int i = 0; i < n * 2; ++i)
                            {
                                int value = Math.Abs((int)pcm[i]);
                                if (value != 0) ++nonzero;
                                if (value > 2) ++audible;
                                peak = Math.Max(peak, value);
                            }
                        }, () => ThreadPool.QueueUserWorkItem(o => { Thread.Sleep(5000); stop.Set(); }));
                        Console.WriteLine("Idle stream incl. startup: {0} ms, {1:F1} CPU ms, {2} GC, {3} packets, {4} nonzero samples",
                            elapsed.ElapsedMilliseconds, (own.TotalProcessorTime - start).TotalMilliseconds,
                            GC.CollectionCount(0) - collections, packets, nonzero);
                        Console.WriteLine("Peak {0}, above threshold {1} samples", peak, audible);
                        return 0;
                    }
                }
                if (args.Length == 3 && args[0] == "--tone")
                {
                    using (var player = new SoundPlayer(Tone(int.Parse(args[1]), int.Parse(args[2]))))
                    {
                        player.Load();
                        if (Console.ReadLine() != "play") return 1;
                        player.PlaySync();
                        Thread.Sleep(200);
                    }
                    return 0;
                }
                // Activation only, no samples read from these two sources.
                foreach (int pid in new[] { 0, -2 })
                {
                    using (var done = new ManualResetEvent(false))
                    {
                        Wasapi.Run(pid, null, done, (qpc, pcm, n) => { throw new Exception("Read after stop"); },
                            () => { Console.WriteLine("Activated {0}", pid); done.Set(); });
                    }
                }
                using (var a = new Track(440, 660))
                using (var b = new Track(784, 392))
                {
                    a.WaitReady(); b.WaitReady();
                    Thread.Sleep(100);
                    a.Play(); b.Play();
                    a.Verify(); b.Verify();
                }
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
