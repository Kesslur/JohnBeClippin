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
        Check(targets.Count == 5, "Unexpected target count");
        Check(targets.Exists(a => a.Pid == 5 && a.Active && a.Name == "Discord") &&
              targets.Exists(a => a.Pid == 6 && !a.Active), "Discord renderers were combined");
        Check(targets.Exists(a => a.Pid == 8 && a.Active), "Active game not isolated");
        Check(targets.Exists(a => a.Pid == 10) && targets.Exists(a => a.Pid == 14 && !a.Active), "Stale parent PID");
        sessions[7] = true;
        targets = Devices.Targets(sessions, processes, 2);
        Check(targets.Count == 5 && targets.Exists(a => a.Pid == 7) && !targets.Exists(a => a.Pid == 8),
            "Nested active sessions overlap");

        // Keep the same sibling sessions alive as their shared parent starts
        // and stops playing. An included parent already captures both children.
        sessions = new Dictionary<int, bool> { { 5, true }, { 6, true } };
        foreach (string image in new[] { "Discord", "discordPTB", "DiscordCanary" })
        {
            for (int pid = 3; pid <= 6; ++pid) processes[pid].Image = image;
            foreach (bool parentActive in new[] { false, true, false })
            {
                sessions[3] = parentActive;
                targets = Devices.Targets(sessions, processes, 2);
                if (parentActive)
                    Check(targets.Count == 1 && targets[0].Pid == 3, "Discord ancestor recorded twice");
                else
                    Check(targets.Count == 2 && targets[0].Pid == 5 && targets[1].Pid == 6,
                        "Independent Discord processes were combined or lost");
            }
        }
        sessions[6] = false;
        targets = Devices.Targets(sessions, processes, 2);
        Check(targets.Count == 2 && targets.Exists(a => a.Pid == 6 && !a.Active),
            "An idle parent prevented arming a new sibling session");
        sessions[6] = true;
        for (int pid = 3; pid <= 6; ++pid) processes[pid].Image = "Browser";
        targets = Devices.Targets(sessions, processes, 2);
        Check(targets.Count == 1 && targets[0].Pid == 3 && targets[0].Active,
            "Non-Discord browser renderers no longer share one stable target");

        // Exhaust every session combination across the two Discord branches.
        // Walking up from each active source must find exactly one loopback.
        for (int pid = 3; pid <= 6; ++pid) processes[pid].Image = "Discord";
        for (int state = 0; state < 81; ++state)
        {
            sessions.Clear();
            int flags = state;
            for (int pid = 3; pid <= 6; ++pid, flags /= 3)
                if (flags % 3 != 0) sessions[pid] = flags % 3 == 2;
            targets = Devices.Targets(sessions, processes, 2);
            foreach (var session in sessions)
            {
                if (!session.Value) continue;
                int captures = 0;
                for (int pid = session.Key; pid > 1; pid = processes[pid].Parent)
                    if (targets.Exists(a => a.Pid == pid && a.Active)) ++captures;
                Check(captures == 1, "Missing or duplicate Discord capture for session state " + state);
            }
        }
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
        if (args.Length == 1 && args[0] == "--grouping-only") return;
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
