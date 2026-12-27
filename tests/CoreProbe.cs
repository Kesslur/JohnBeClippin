using System;
using System.IO;
using System.Linq;
using JohnBeClippin;

// No device access. Drive the actual replay buffer with synthetic QPC packets.
internal static class CoreProbe
{
    const int Rate = History.Rate;
    const long Origin = 9876543L * Rate;
    static int checks;

    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        checks++;
    }

    static void Reject<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { checks++; return; }
        throw new Exception(label);
    }

    static long Stamp(long frame)
    {
        return (frame * 10000000L + Rate / 2) / Rate;
    }

    static short[] Constant(int frames, short left, short right)
    {
        short[] data = new short[2 * frames];
        for (int i = 0; i < frames; i++) { data[i * 2] = left; data[i * 2 + 1] = right; }
        return data;
    }

    static void Equal(short[] got, short[] expected, string label)
    {
        Check(got.Length == expected.Length, label + " length");
        for (int i = 0; i < got.Length; i++)
            if (got[i] != expected[i]) throw new Exception(String.Format(
                "{0} at sample {1}: expected {2}, got {3}", label, i, expected[i], got[i]));
        checks++;
    }

    static void HistoryChecks()
    {
        for (int i = 0; i < Rate; i++)
            if (History.Frame(Stamp(Origin + i)) != Origin + i) throw new Exception("QPC conversion drift.");
        checks++;
        var h = new History(1, Origin);
        h.Append(Stamp(Origin - 100), Constant(300, 123, -456), 300);
        Equal(h.Read(Origin - 100, 100), new short[200], "pre-launch packets");
        Equal(h.Read(Origin, 200), Constant(200, 123, -456), "partial first packet");
        h.Append(Stamp(Origin + 202), Constant(300, -101, 202), 300);
        Equal(h.Read(Origin + 200, 300), Constant(300, -101, 202), "packet jitter");
        h.Append(Stamp(Origin + 300), Constant(400, 303, -404), 400);
        Equal(h.Read(Origin + 200, 300), Constant(300, -101, 202), "overlap preserves original");
        Equal(h.Read(Origin + 500, 200), Constant(200, 303, -404), "overlap keeps new tail");
        h.Append(Stamp(Origin + 8500), Constant(1100, -32768, 0), 1100);
        Equal(h.Read(Origin + 700, 7800), new short[15600], "sparse silence");
        Equal(h.Read(Origin + 8500, 1100), Constant(1100, -32768, 0), "page boundary");
        Check(h.HasSignal(Origin + 9599) && !h.HasSignal(Origin + 9600), "last signal endpoint");
        int[] bars = new int[10];
        h.Peaks(Origin, Rate / 10, bars);
        Check(bars[0] == 456 && bars[1] == 404 && bars.Skip(2).All(x => x == 0), "stereo peak bins");
        h.Peaks(Origin + Rate / 10, Rate / 10, bars);
        Check(bars[9] == 32768 && bars[0] == 456, "full negative sample level and peak accumulation");
        // Recycle the same page after a whole ring of elapsed time.
        h.Append(Stamp(Origin + 2 * Rate + 100), Constant(50, 77, 88), 50);
        Equal(h.Read(Origin + 2 * Rate, 100), new short[200], "reused page clears prefix");
        Equal(h.Read(Origin + 2 * Rate + 150, 800), new short[1600], "reused page clears suffix");
        Equal(h.Read(Origin + 2 * Rate + 8500, 1100), new short[2200], "expired page during silence");

        h = new History(3, Origin);
        int count = 11 * Rate + 157;
        short[] data = new short[count * 2];
        for (int i = 0; i < data.Length; i++) data[i] = (short)((i * 29) % 62003 - 31001);
        short[] packet = new short[2 * 777];
        for (int i = 0; i < count; i += 777)
        {
            int n = Math.Min(count - i, 777);
            Array.Copy(data, i * 2, packet, 0, n * 2);
            h.Append(Stamp(Origin + i), packet, n);
        }
        Array.Clear(packet, 0, packet.Length);
        long end = Origin + count;
        Equal(h.Read(end - 3 * Rate, 3 * Rate), data.Skip((count - 3 * Rate) * 2).ToArray(), "multiple ring wraps");
        h.Resize(1, end);
        Equal(h.Read(end - Rate, Rate), data.Skip((count - Rate) * 2).ToArray(), "shrink keeps tail");
        h.Resize(4, end);
        Equal(h.Read(end - 4 * Rate, 3 * Rate), new short[6 * Rate], "grow does not restore discarded audio");
        Equal(h.Read(end - Rate, Rate), data.Skip((count - Rate) * 2).ToArray(), "grow preserves recent data");
        h.Append(Stamp(end), Constant(Rate, -19, 99), Rate);
        Equal(h.Read(end, Rate), Constant(Rate, -19, 99), "append after resize");
    }

    static void EditChecks()
    {
        Check(!Clips.Audible(null) && !Clips.Audible(new short[] { -2, 2 }) &&
            Clips.Audible(new short[] { -3, 0 }), "silence threshold");
        var a = new short[] { 23000, -25000, 2000, -6000 };
        var b = new short[] { 17000, -15000, -2000, -4000 };
        Equal(Clips.Mix(new[] { a, b }), new short[] { 32767, -32767, 0, -8191 }, "peak limiting");
        Equal(Clips.Mix(new[] { a }), a, "solo source");
        Equal(Clips.Mix(new[] { Constant(20, 120, -80), Constant(20, 35, 42) }),
            Constant(20, 155, -38), "unclipped sum");
        int length = 7 * Rate;
        short[] data = Constant(length, 0, 0);
        data[2 * (6 * Rate) + 1] = short.MinValue;
        Check(Clips.DiscordLimit == Rate * 49 / 10 && Clips.Limit == Rate * 10, "Discord and editor lengths");
        Check(Clips.AutoStart(data) == 6 * Rate + Rate / 10 - Clips.DiscordLimit, "auto trim reaction gap");
        data[0] = -400;
        data[data.Length - 2] = 200;
        Check(Clips.AutoStart(data) == length - Clips.DiscordLimit, "auto trim at end");
        Check(Clips.AutoStart(new short[Rate]) == 0, "short trim");
        var longer = Constant(12 * Rate, 800, -800);
        Check(Clips.AutoStart(12 * Rate, 11 * Rate, Clips.Limit) == Rate + Rate / 10, "editor trim reaction gap");
        foreach (int frames in new[] { Clips.DiscordLimit, Clips.DiscordLimit + 1, Clips.Limit })
            Check(Clips.Selection(longer, Rate, frames).Length == frames * 2, "editor selection " + frames);
        Reject<ArgumentException>(() => Clips.Selection(longer, 0, Clips.Limit + 1), "oversized selection");
        Reject<ArgumentException>(() => Clips.Selection(data, -1, 100), "negative selection");
        Reject<ArgumentException>(() => Clips.Selection(data, length - 10, 12), "selection outside clip");
        var flat = Constant(2000, 12000, -13000);
        var selected = Clips.Selection(flat, 400, 1000);
        Check(selected.Length == 2000 && selected[0] == 0 && selected[1] == 0 &&
            selected[1999] == 0 && selected[1998] == 0 && selected[1000] == 12000 && selected[1001] == -13000,
            "stereo fades");
        Equal(flat, Constant(2000, 12000, -13000), "editor leaves original intact");
    }

    static void FileChecks(string root)
    {
        var pc = new Channel(-2, "PC audio", null, 8, null);
        var mic = new Channel(-1, "Microphone", null, 8, null);
        var game = new Channel(101, "Game:Test", null, 8, null);
        var chat = new Channel(102, "Game?Test", null, 8, null);
        var silent = new Channel(103, "Silent", null, 8, null);
        int frames = 6 * Rate + 13;
        long first = History.Now + Rate;
        var take = new Take { Pc = pc, Mic = mic, Apps = new[] { game, chat, silent },
            First = first, Frames = frames, Time = new DateTime(2026, 1, 2, 3, 4, 5, 678) };
        silent.Buffer.Append(Stamp(first), new short[2000], 1000);
        Reject<InvalidOperationException>(() => Clips.Save(take, root), "refuse silent clip");
        Check(!Directory.EnumerateDirectories(root).Any(), "no silent output folder");
        // Simulate independently captured full system audio, application streams and a gated microphone.
        pc.Buffer.Append(Stamp(first), Constant(frames, 1100, -2500), frames);
        pc.Buffer.Append(Stamp(first + frames), Constant(200, 30000, 30000), 200);
        mic.Buffer.Append(Stamp(first + Rate), Constant(Rate, 500, 450), Rate);
        game.Buffer.Append(Stamp(first), Constant(frames, 900, -2200), frames);
        chat.Buffer.Append(Stamp(first), Constant(frames, 200, -300), frames);
        Clip clip = Clips.Save(take, root);
        Check(clip.Warning == null, "MP3 export failed: " + clip.Warning);
        Check(clip.Tracks.Length == 5 && Clip.FileName(clip.Tracks[0]) == "Full mix" &&
            Clip.FileName(clip.Tracks[1]) == "PC audio", "track count and defaults");
        Check(File.Exists(clip.MainMp3) && Directory.GetFiles(clip.Folder).Length == 5, "all five MP3 exports");
        foreach (string file in clip.Tracks)
        {
            string name = Clip.FileName(file);
            short[] samples = Clips.ReadWave(file);
            Check(samples.Length == frames * 2 && new FileInfo(file).Length == frames * 4 + 44, "WAV length " + name);
            string mp3 = Path.Combine(clip.Folder, name + ".mp3");
            long bytes = new FileInfo(mp3).Length;
            Check(bytes > 95000 && bytes < 101000, "soundboard duration and file size " + name);
            using (MemoryStream preview = Clips.Preview(samples))
                Check(preview.Position == 0 && File.ReadAllBytes(file).SequenceEqual(preview.ToArray()), "preview " + name);
            short[] expected;
            switch (name)
            {
                case "Full mix":
                    expected = Constant(frames, 1100, -2500);
                    Array.Copy(Constant(Rate, 1600, -2050), 0, expected, Rate * 2, Rate * 2);
                    break;
                case "Microphone":
                    expected = new short[frames * 2];
                    Array.Copy(Constant(Rate, 500, 450), 0, expected, Rate * 2, Rate * 2);
                    break;
                case "PC audio": expected = Constant(frames, 1100, -2500); break;
                case "App - Game_Test": expected = Constant(frames, 900, -2200); break;
                case "App - Game_Test (2)": expected = Constant(frames, 200, -300); break;
                default: throw new Exception("Unexpected track " + name);
            }
            Equal(samples, expected, "isolated track " + name);
        }
        string cut = Path.Combine(root, "cut.mp3");
        Clips.Export(cut, Clips.ReadWave(clip.Tracks[0]), Rate, Rate);
        Check(new FileInfo(cut).Length > 19000 && new FileInfo(cut).Length < 23000, "one-second trimmed export");
        Reject<IOException>(() => Clips.Export(cut, Constant(Rate, 15, 16), 0, Rate), "prevent overwrite");
        Check(Directory.GetFiles(root).Length == 1, "clean failed temporary export");
        Reject<InvalidDataException>(() => Clips.ReadWave(cut), "reject invalid WAV");
        string extended = Path.Combine(root, "extended.mp3");
        var source = Constant(11 * Rate, 1200, -1200);
        Reject<ArgumentException>(() => Clips.Export(extended, source, 0, Clips.Limit + 1), "oversized export");
        Clips.Export(extended, source, Rate, Clips.Limit);
        long size = new FileInfo(extended).Length;
        Check(size >= 200000 && size < 203000, "ten-second trimmed export");

        take.Pc = take.Mic = null;
        take.Frames = Rate;
        Clip fallback = Clips.Save(take, root);
        Check(clip.Folder != fallback.Folder && fallback.Tracks.Length == 3 && fallback.Warning == null, "same timestamp retry");
        Equal(Clips.ReadWave(fallback.Tracks[0]), Constant(Rate, 1100, -2500), "app-only mix");
        take.Apps = new Channel[0];
        take.First += Rate;
        take.Mic = mic;
        Clip voice = Clips.Save(take, root);
        Check(voice.Tracks.Length == 1 && Clip.FileName(voice.Tracks[0]) == "Microphone" && File.Exists(voice.MainMp3),
            "voice alone");
        Check(Clip.Recent(root).Length == 3 && File.Exists(clip.MainMp3), "recover saved clips");
    }

    static void MicChecks()
    {
        bool held = false;
        var mic = new Channel(-1,"Voice",null,2,() => held);
        var samples = Constant(441,500,510);
        long past = History.Now - 44100;
        mic.Accept(Stamp(past),samples,441);
        Check(!mic.Speaking && !mic.Buffer.HasSignal(0),"PTT closed");
        held = true;
        mic.Accept(Stamp(past+441),samples,441);
        mic.Accept(Stamp(past+882),samples,441);
        Check(mic.Speaking && !mic.Buffer.HasSignal(0),"Ignore delayed pre-press packets");
        long t = History.Now;
        // A real driver delivers an already captured packet, never a future one.
        while (History.Now < t+441) System.Threading.Thread.Sleep(1);
        mic.Accept(Stamp(t),samples,441);
        held = false;
        long released = History.Now;
        mic.ObserveGate(false,released);
        mic.Accept(Stamp(released),samples,441);
        Equal(mic.Buffer.Read(t,441),samples,"PTT passes stereo while held");
        Check(!mic.Speaking && !Clips.Audible(mic.Buffer.Read(released,441)),"PTT stops immediately");
        var open = new Channel(-1,"Voice",null,2,null);
        t = History.Now + 441;
        open.Accept(Stamp(t),samples,441);
        Equal(open.Buffer.Read(t,441),samples,"Open mic");
        var silence = new History(2,0);
        silence.Append(Stamp(t),Constant(441,1,-1),441);
        Check(!silence.HasSignal(0),"Ignore PCM dither");
    }

    static void SettingsChecks(string root)
    {
        string local = Path.Combine(root,"Local");
        string music = Path.Combine(root,"Music");
        string prior = Path.Combine(local,Settings.PreviousName,"Settings.xml");
        string oldFolder = Path.Combine(music,Settings.PreviousName);
        Directory.CreateDirectory(Path.GetDirectoryName(prior));
        Directory.CreateDirectory(oldFolder);
        const string xml = "<Settings><Seconds>20</Seconds><Hotkey>119</Hotkey><TalkKey>86</TalkKey>" +
            "<Mode>0</Mode><Separate>true</Separate></Settings>";
        File.WriteAllText(prior,xml);
        var s = Settings.Load(local,music);
        Check(!s.NeedsFolder && s.Warning == null && File.Exists(s.StoragePath) && s.StoragePath != prior,"Migrate existing preferences");
        Check(s.Folder == oldFolder && s.Seconds == 20 && s.Hotkey == 119 && s.TalkKey == 86,"Original folder and keys");
        Check(s.StartWithWindows && !s.Paused && s.Mode == 0 && s.Separate,"Launch defaults for upgrade");
        s.Seconds = 45;
        s.Hotkey = 0x79 | 512;
        s.TalkKey = 6;
        s.Device = "USB & headset <stereo>";
        s.Folder = Path.Combine(music,"My & your clips");
        s.Mode = 2;
        s.StartWithWindows = s.Separate = false;
        s.Paused = true;
        s.Save();
        var updated = Settings.Load(local,music);
        Check(updated.Warning == null && updated.Paused && !updated.Separate && !updated.StartWithWindows,"Pause, split, startup retained");
        Check(updated.Hotkey == s.Hotkey && updated.TalkKey == s.TalkKey && updated.Seconds == 45,"Both bindings retained");
        Check(updated.Folder == s.Folder && updated.Device == s.Device && updated.Mode == 2,"Custom folder and input retained");
        Check(File.ReadAllText(prior) == xml,"Original settings untouched");
        File.WriteAllText(s.StoragePath,File.ReadAllText(s.StoragePath).Replace("<Seconds>45","<Seconds>oops"));
        var broken = Settings.Load(local,music);
        Check(broken.Seconds == 15 && !broken.StartWithWindows && broken.Device == s.Device && broken.Paused,
            "One bad field cannot reset the rest");
        File.WriteAllText(s.StoragePath,"<Settings><Seconds>301</Seconds><Paused>true</Paused></Settings>");
        var oversized = Settings.Load(local,music);
        Check(oversized.Seconds == 15 && oversized.Paused,"Reject an oversized persisted replay without losing pause");
        Check(Settings.Load(Path.Combine(root,"MissingPrefs"),music).Folder == oldFolder,"Previous clips without XML");
        var clean = Settings.Load(Path.Combine(root,"Fresh"),Path.Combine(root,"New music"));
        Check(clean.Warning == null && clean.Folder.EndsWith("JohnBeClippin") && clean.Mode == 0 &&
            clean.StartWithWindows && clean.Seconds == 15 && clean.Separate && clean.Hotkey == 0x24 &&
            clean.DiscordAuto && clean.TalkKey == 0 && clean.DiscordKey == 0 && clean.NeedsFolder,"New user preferences");
        string exe = Path.Combine(root,"folder with spaces","JohnBeClippin.exe");
        Check(Startup.Command(exe) == "\"" + exe + "\" --background","Startup safely quotes the full path");
    }

    [MTAThread]
    static int Main()
    {
        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string root = Path.GetFullPath(Path.Combine(home, "CoreTest-" + Guid.NewGuid().ToString("N")));
        try
        {
            HistoryChecks();
            MicChecks();
            EditChecks();
            Directory.CreateDirectory(root);
            FileChecks(root);
            SettingsChecks(root);
            Console.WriteLine("{0} replay, mixing, editing, preference and file checks passed.", checks);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && String.Equals(Path.GetDirectoryName(root), home.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(root).StartsWith("CoreTest-", StringComparison.Ordinal))
                Directory.Delete(root, true);
        }
    }
}
