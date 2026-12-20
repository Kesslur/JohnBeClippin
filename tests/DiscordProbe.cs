using System;
using System.IO;
using JohnBeClippin;

// Default runs use only generated preferences. No microphone or global hotkeys.
internal static class DiscordProbe
{
    static int checks;
    static DateTime stamp = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        checks++;
    }

    static void Expect(int expected, params string[] keys)
    {
        int actual = DiscordShortcut.Parse(keys);
        Check(actual == expected, "Unexpected shortcut for " + String.Join(" + ", keys));
    }

    static void KeyChecks()
    {
        Check(DiscordShortcut.Parse(null) == 0 && !Shortcuts.Held(0), "An empty slot is inactive");
        Expect(0);
        Expect(0, new string[] { null });
        Expect(0, "");
        Expect(0, new string('a', 33));
        Expect(0, "unknown");
        Expect(0, "mouse0");
        Expect(0, "mouse1");
        Expect(0, "mouse5");
        Expect(0, "f25");
        Expect(0, "ctrl", "v", "w");
        Expect(0, "ctrl", "leftctrl", "v");
        Expect(0, "ctrl", "shift");
        Expect(0, "ctrl", "alt", "shift", "v", "extra");
        Expect(0, "meta", "v");
        Expect(4, "mouse2");
        Expect(5, "mouse3");
        Expect(6, "mouse4");
        Check(Shortcuts.Label(5) == "Mouse 4", "Discord mouse3 maps to the Windows back button");
        Expect(0x56, "v");
        Expect(0x56, "KeyV");
        Expect(0x24, "Home");
        Expect(0x87, "F24");
        Expect(0x63, "numpad3");
        Expect(0xa2, "left_ctrl");
        Expect(0xa5, "Right Alt");
        Expect(0x200 | 5, "Ctrl", "mouse3");
        int left = DiscordShortcut.Parse(new[] { "left_ctrl", "mouse3" });
        Check(Shortcuts.ModifierKey(left,17) == 162 && (left & 255) == 5, "Honor the specified modifier side");
        Check(Shortcuts.Conflicts(512 | 86,86) && !Shortcuts.Conflicts(86,512 | 86) &&
              Shortcuts.Conflicts(512 | 86,162) && !Shortcuts.Conflicts(512 | 86,164), "Chord overlap protection");
        Expect(0x700 | 0x56, "ALT", "Shift", "V", "Control");
    }

    static string Voice(string inner)
    {
        return "{\"desktop.keybinds\":\"ignored\",\"desktop.voice\":\"" + inner.Replace("\"", "\\\"") + "\"}";
    }

    static string Enabled(string name)
    {
        return Voice("{\"push_to_talk\":true,\"ptt_keys\":[\"" + name + "\"],\"other\":123}");
    }

    static void Write(string path, string text)
    {
        File.WriteAllText(path, text);
        // Distinct timestamps even on volumes with coarse write times.
        stamp = stamp.AddSeconds(4);
        File.SetLastWriteTimeUtc(path, stamp);
    }

    static void FileChecks(string root, string path)
    {
        var reader = new DiscordShortcut(root);
        Check(reader.Read() == 0 && !Directory.Exists(root), "Missing profile stays absent");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string original = Enabled("mouse3");
        Write(path, original);
        Check(reader.Read() == 5, "Import the default side button");
        for (int i = 0; i < 1000; i++) Check(reader.Read() == 5, "Stable cached lookup");
        Check(File.ReadAllText(path) == original, "Never rewrite the preference file");

        Write(path, Enabled("mouse4"));
        Check(reader.Read() == 6, "Detect same-size changes by write time");
        var before = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, Enabled("v"));
        File.SetLastWriteTimeUtc(path, before);
        Check(reader.Read() == 0x56, "Detect size changes with the same timestamp");

        Write(path + ".next", Voice("{\"push_to_talk\":true,\"ptt_keys\":[\"ctrl\",\"mouse3\"]}"));
        File.Replace(path + ".next", path, null);
        Check(reader.Read() == (512 | 5), "Follow atomic replacement");
        Write(path, Enabled("space"));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(reader.Read() == 0, "Locked update cannot reuse the previous key");
        Check(reader.Read() == 32, "Retry after unlock");
        File.Delete(path);
        Check(reader.Read() == 0, "Removal clears the imported key");

        string[] bad = {
            "", "{", "{}", "null", "{\"desktop.voice\":null}", Voice("{"),
            Voice("{\"ptt_keys\":[\"v\"]}"),
            Voice("{\"push_to_talk\":false,\"ptt_keys\":[\"v\"]}"),
            Voice("{\"push_to_talk\":true,\"ptt_keys\":[]}"),
            Voice("{\"push_to_talk\":true,\"ptt_keys\":null}"),
            Voice("{\"push_to_talk\":true,\"ptt_keys\":[2]}"),
            Voice("{\"push_to_talk\":\"true\",\"ptt_keys\":[\"v\"]}"),
            Voice("{\"push_to_talk\":true,\"ptt_keys\":[\"ctrl\",\"unsupported\"]}"),
            Enabled("v") + new string(' ', 512 * 1024)
        };
        for (int i = 0; i < bad.Length; i++)
        {
            Write(path, original);
            Check(reader.Read() == 5, "Valid data recovers after a read failure");
            Write(path, bad[i]);
            Check(reader.Read() == 0, "Unusable preferences close the gate, case " + i);
        }
        for (int i = 0; i < 120; i++)
        {
            Write(path, i % 3 == 0 ? original : i % 3 == 1 ? "{" : Enabled("F9"));
            int expected = i % 3 == 0 ? 5 : i % 3 == 1 ? 0 : 0x78;
            Check(reader.Read() == expected && reader.Read() == expected, "Rapid rewrite " + i);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--installed-check")
        {
            int key = new DiscordShortcut(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)).Read();
            Console.WriteLine(key == 0 ? "No supported Discord PTT shortcut available." : Shortcuts.Label(key));
            return key == 0 ? 1 : 0;
        }
        if (args.Length != 0) return 2;

        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string root = Path.Combine(home, "DiscordTest-" + Guid.NewGuid().ToString("N"));
        string discord = Path.Combine(root, "discord");
        string phoenix = Path.Combine(discord, "phoenix");
        string path = Path.Combine(phoenix, "roaming_prefs.json");
        try
        {
            KeyChecks();
            FileChecks(root, path);
            Console.WriteLine("{0} Discord PTT mapping, cache, failure and recovery checks passed.", checks);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && Path.GetDirectoryName(root) == home.TrimEnd('\\') &&
                Path.GetFileName(root).StartsWith("DiscordTest-", StringComparison.Ordinal))
            {
                File.Delete(path + ".next");
                File.Delete(path);
                Directory.Delete(phoenix);
                Directory.Delete(discord);
                Directory.Delete(root);
            }
        }
    }
}
