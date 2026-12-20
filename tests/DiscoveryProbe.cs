// End-to-end Windows audio smoke test. Run on a quiet desktop with an active
// playback device. Two quiet generated tones and the recorder live in sibling
// processes so the normal preview-exclusion policy applies. No mic or file I/O.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Windows.Threading;

namespace JohnBeClippin
{
    internal static class DiscoveryProbe
    {
        const int Rate = History.Rate;
        const int A = 500, B = 780;
        const int Offset = Rate / 2, Duration = Rate * 5 / 2;

        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static Process Launch(string args)
        {
            return Process.Start(new ProcessStartInfo(typeof(DiscoveryProbe).Assembly.Location, args)
                { UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true });
        }

        static int Result(Process process)
        {
            Check(process.WaitForExit(15000), "Child process timeout");
            Console.Write(process.StandardOutput.ReadToEnd());
            Console.Error.Write(process.StandardError.ReadToEnd());
            return process.ExitCode;
        }

        static void Play(int hz, long start)
        {
            using (var data = new MemoryStream())
            using (var writer = new BinaryWriter(data))
            {
                writer.Write(0x46464952); writer.Write(36 + Duration * 4);
                writer.Write(0x45564157); writer.Write(0x20746D66); writer.Write(16);
                writer.Write((short)1); writer.Write((short)2);
                writer.Write(Rate); writer.Write(Rate * 4);
                writer.Write((short)4); writer.Write((short)16);
                writer.Write(0x61746164); writer.Write(Duration * 4);
                for (int i = 0; i < Duration; ++i)
                {
                    double gain = 96 * Math.Min(1, Math.Min(i, Duration - i) / 500.0);
                    short s = (short)(gain * Math.Sin(i * 2 * Math.PI * hz / Rate));
                    writer.Write(s); writer.Write(s);
                }
                data.Position = 0;
                using (var player = new SoundPlayer(data))
                {
                    player.Load();
                    while (History.Now < start)
                        Thread.Sleep((int)Math.Max(1, (start - History.Now) * 1000 / Rate - 10));
                    player.PlaySync();
                }
            }
        }

        // Average narrow-band amplitude across ten independent 100 ms windows.
        // This tolerates small clock drift between the output device and QPC.
        static double Level(short[] samples, int first, int hz)
        {
            const int n = Rate / 10;
            double total = 0;
            for (int block = 0; block < 10; block++)
            {
                double x = 0, y = 0;
                for (int i = 0; i < n; ++i)
                {
                    double angle = i * 2 * Math.PI * hz / Rate;
                    double sample = samples[(first + block * n + i) * 2];
                    x += sample * Math.Cos(angle);
                    y += sample * Math.Sin(angle);
                }
                total += Math.Sqrt(x * x + y * y) * 2 / n;
            }
            return total / 10;
        }

        static void CheckTrack(Take take, int pid, int hz, int otherHz, int onset, int overlap)
        {
            Channel track = take.Apps.SingleOrDefault(c => c.Pid == pid);
            Check(track != null, "Session not found for PID " + pid);
            Check(track.Error == null, track.Error);
            short[] samples = track.Buffer.Read(take.First, take.Frames);
            int first = Array.FindIndex(samples, s => s > 5 || s < -5);
            int last = Array.FindLastIndex(samples, s => s > 5 || s < -5);
            Check(first >= 0, "Silent application track " + pid);
            double startMs = (first / 2 - onset) * 1000.0 / Rate;
            double endMs = (last / 2 - onset - Duration) * 1000.0 / Rate;
            double wanted = Level(samples, overlap, hz), other = Level(samples, overlap, otherHz);
            Console.WriteLine("{0} Hz PID {1}: onset {2:F1} ms, end {3:F1} ms, own/other {4:F2}/{5:F2}",
                hz, pid, startMs, endMs, wanted, other);
            Check(startMs >= -30 && startMs < 450, "Unexpected application onset");
            Check(Math.Abs(endMs) < 200, "End misaligned with mark");
            Check(wanted > 15 && other < wanted * 0.08, "Application tracks not isolated");
        }

        static void Verify(Take take, long start, int a, int b)
        {
            Check(take != null && take.Frames == 5 * Rate, "Wrong rolling window");
            Check(take.Mic == null && take.Pc != null && take.Pc.Ready, "Unexpected source topology");
            int onset = checked((int)(start - take.First));
            Check(onset >= Rate && onset < 2 * Rate, "Timestamp out of range");
            int overlap = onset + Rate;
            CheckTrack(take, a, A, B, onset, overlap);
            CheckTrack(take, b, B, A, onset + Offset, overlap);
            short[] mix = take.Pc.Buffer.Read(take.First, take.Frames);
            double levelA = Level(mix, overlap, A), levelB = Level(mix, overlap, B);
            Console.WriteLine("5 s PC mix: both frequencies {0:F2}/{1:F2}", levelA, levelB);
            Check(levelA > 15 && levelB > 15, "Missing source in full PC mix");
        }

        static void Record(long start, int a, int b)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            int scans = 0;
            using (var self = Process.GetCurrentProcess())
            using (var recorder = new Recorder(5))
            using (var discovery = new Discovery(dispatcher, state =>
            {
                scans++;
                recorder.DiscoveryError = state.Error;
                recorder.Refresh(state.Apps, state.Output, false);
            }))
            {
                recorder.Resume();
                discovery.Update(recorder);
                TimeSpan cpu = TimeSpan.Zero;
                long baseline = 0;
                int gen0 = 0;
                bool checkedIdle = false;
                Exception failure = null;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                timer.Tick += delegate
                {
                    try
                    {
                        long now = History.Now;
                        Check(recorder.DiscoveryError == null, recorder.DiscoveryError);
                        Check(recorder.Mic == null, "Unexpected microphone stream");
                        if (baseline == 0 && scans > 0 && recorder.Pc.Ready)
                        {
                            baseline = now;
                            cpu = self.TotalProcessorTime;
                            gen0 = GC.CollectionCount(0);
                        }
                        if (!checkedIdle && now >= start - Rate / 4)
                        {
                            Check(baseline > 0 && now < start, "Recorder did not start in time");
                            var idle = recorder.Mark();
                            Check(idle != null && !idle.Apps.Any(c => c.Pid == a || c.Pid == b),
                                "Tone processes captured before playback");
                            Console.WriteLine("Baseline {0:F2} s: {1:F1} CPU ms, {2} GC, {3} app streams",
                                (now - baseline) / (double)Rate, (self.TotalProcessorTime - cpu).TotalMilliseconds,
                                GC.CollectionCount(0) - gen0, idle.Apps.Length);
                            checkedIdle = true;
                        }
                        if (now < start + Duration + Offset + Rate / 2) return;
                        Verify(recorder.Mark(), start, a, b);
                        Console.WriteLine("Passed automatic discovery and replay after {0} scans.", scans);
                    }
                    catch (Exception ex) { failure = ex; }
                    timer.Stop();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                };
                timer.Start();
                Dispatcher.Run();
                if (failure != null) throw failure;
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length == 3 && args[0] == "--tone")
                    Play(int.Parse(args[1]), long.Parse(args[2]));
                else if (args.Length == 4 && args[0] == "--record")
                    Record(long.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]));
                else
                {
                    long start = History.Now + 3 * Rate;
                    using (var a = Launch("--tone " + A + " " + start))
                    using (var b = Launch("--tone " + B + " " + (start + Offset)))
                    using (var recorder = Launch("--record " + start + " " + a.Id + " " + b.Id))
                    {
                        int result = Result(recorder);
                        Check(Result(a) == 0 && Result(b) == 0, "Tone playback failed");
                        return result;
                    }
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
