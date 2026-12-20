using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Threading;
using JohnBeClippin;

internal static class DevicesProbe
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void TestGrouping()
    {
        var processes = new Dictionary<int, Devices.ProcessInfo>();
        Action<int, int, string> add = delegate(int pid, int parent, string image)
        {
            processes[pid] = new Devices.ProcessInfo { Id = pid, Parent = parent, Image = image, Started = pid };
        };
        add(1, 0, "explorer");
        add(2, 1, "JohnBeClippin");
        add(3, 1, "Discord");
        add(4, 3, "discord");
        add(5, 4, "Discord");
        add(6, 3, "Discord");
        add(7, 1, "Launcher");
        add(8, 7, "Game");
        add(9, 8, "Helper");
        add(10, 14, "Music");
        add(14, 1, "Voice");
        var sessions = new Dictionary<int, bool> {
            { 1, true }, { 2, true }, { 4, false }, { 5, true }, { 6, false },
            { 7, false }, { 8, true }, { 9, true }, { 10, true }, { 14, false }, { 15, true }
        };
        var targets = Devices.Targets(sessions, processes, 2);
        Check(targets.Count == 4, "Unexpected target count");
        Check(targets[0].Pid == 3 && targets[0].Active, "Discord children did not merge");
        Check(targets[1].Pid == 8 && targets[1].Active, "Active game not isolated");
        Check(targets[2].Pid == 10 && targets[3].Pid == 14 && !targets[3].Active, "Stale parent PID");
        sessions[7] = true;
        targets = Devices.Targets(sessions, processes, 2);
        Check(targets.Count == 4 && targets[1].Pid == 7, "Nested active sessions overlap");
        Console.WriteLine("Grouping passed");
    }

    [MTAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--silent-child")
        {
            using (var data = new MemoryStream())
            using (var writer = new BinaryWriter(data))
            {
                writer.Write(0x46464952); writer.Write(36 + 88200); writer.Write(0x45564157);
                writer.Write(0x20746D66); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
                writer.Write(44100); writer.Write(88200); writer.Write((short)2); writer.Write((short)16);
                writer.Write(0x61746164); writer.Write(88200); writer.Write(new byte[88200]);
                data.Position = 0;
                using (var player = new SoundPlayer(data))
                {
                    player.PlayLooping();
                    Console.ReadLine();
                    player.Stop();
                }
            }
            return;
        }
        TestGrouping();
        foreach (bool input in new[] { false, true })
        {
            var devices = input ? Devices.Inputs() : Devices.Outputs();
            string id = Devices.DefaultId(input);
            Console.WriteLine("{0} {1}, default {2}", devices.Count, input ? "inputs" : "outputs",
                devices.Exists(d => d.Id == id) ? "present" : "none");
            foreach (var d in devices) Check(!String.IsNullOrEmpty(d.Name), "Empty name");
        }
        var apps = Devices.Apps();
        Console.WriteLine("{0} audio apps, {1} active", apps.Count, apps.FindAll(a => a.Active).Count);
        int iterations = args.Length > 0 ? Int32.Parse(args[0]) : 20;
        var startInfo = new ProcessStartInfo(typeof(DevicesProbe).Assembly.Location, "--silent-child")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
        };
        using (var created = new AutoResetEvent(false))
        using (var watcher = new SessionWatcher(() => created.Set()))
        {
            int runs = args.Length > 1 ? Int32.Parse(args[1]) : 2;
            for (int run = 0; run < runs; ++run)
            {
                for (int i = 0; i < 15; ++i) watcher.Refresh();
                created.Reset();
                var startup = Stopwatch.StartNew();
                using (var child = Process.Start(startInfo))
                {
                    Check(created.WaitOne(3000), "No new session callback");
                    double wait = startup.Elapsed.TotalMilliseconds;
                    bool live = Devices.Apps().Exists(a => a.Pid == child.Id && a.Active);
                    bool immediate = live;
                    while (!live && startup.Elapsed.TotalMilliseconds - wait < 2000)
                    {
                        Thread.Sleep(8);
                        live = Devices.Apps().Exists(a => a.Pid == child.Id && a.Active);
                    }
                    Check(live, "No live session observed following callback");
                    Console.WriteLine("Callback {0:F1} ms incl. startup, active {1:F1} ms later, immediate {2}",
                        wait, startup.Elapsed.TotalMilliseconds - wait, immediate);
                    child.StandardInput.WriteLine();
                    Check(child.WaitForExit(3000), "Child did not exit");
                }
            }
        }
        using (var child = Process.Start(startInfo))
        using (var p = Process.GetCurrentProcess())
        {
            bool detected = false;
            for (int i = 0; i < 30 && !detected; ++i)
            {
                Thread.Sleep(100);
                detected = Devices.Apps().Exists(a => a.Pid == child.Id && a.Active);
            }
            Check(detected, "No active audio session found for the silent test process");
            Console.WriteLine("Detected the test child");
            int handles = p.HandleCount;
            var clock = Stopwatch.StartNew();
            var cpu = p.TotalProcessorTime;
            for (int i = 0; i < iterations; ++i)
            {
                apps = Devices.Apps();
                Check(!apps.Exists(a => a.Pid == p.Id), "Recorder targets itself");
            }
            p.Refresh();
            Console.WriteLine("Per scan {0:F2} ms elapsed, {1:F2} ms CPU. Handle delta {2}",
                clock.Elapsed.TotalMilliseconds / iterations, (p.TotalProcessorTime - cpu).TotalMilliseconds / iterations,
                p.HandleCount - handles);
            child.StandardInput.WriteLine();
            child.WaitForExit(3000);
        }
    }
}
