using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Serialization;
using System.Windows.Input;

namespace JohnBeClippin
{
    public sealed class Settings
    {
        public int Seconds = 15;
        public int Hotkey = 0x77; // F8
        public int TalkKey = 0x56; // V
        public int Mode;
        public bool Separate = true;
        public bool StartWithWindows = true;
        public bool Paused;
        public string Device;
        public string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "JohnBeClippin");
        internal string StoragePath;
        internal string Warning;
        internal const string PreviousName = "JohnClipper";

        public static Settings Load()
        {
            return Load(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        }

        static int Number(XmlElement root, string name, int fallback)
        {
            int value;
            return root[name] != null && Int32.TryParse(root[name].InnerText, out value) ? value : fallback;
        }

        static bool Flag(XmlElement root, string name, bool fallback)
        {
            bool value;
            return root[name] != null && Boolean.TryParse(root[name].InnerText, out value) ? value : fallback;
        }

        internal static Settings Load(string local, string music)
        {
            string path = Path.Combine(local, "JohnBeClippin", "Settings.xml");
            string legacy = Path.Combine(local, PreviousName, "Settings.xml");
            string oldClips = Path.Combine(music, PreviousName);
            var s = new Settings { StoragePath = path, Folder = Path.Combine(music, "JohnBeClippin") };
            bool migrating = !File.Exists(path);
            if (migrating && Directory.Exists(oldClips)) s.Folder = oldClips;
            string source = migrating ? legacy : path;
            if (File.Exists(source))
            try
            {
                var doc = new XmlDocument { XmlResolver = null };
                using (var file = XmlReader.Create(source, new XmlReaderSettings { XmlResolver = null,
                        DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 32768 }))
                    doc.Load(file);
                XmlElement root = doc.DocumentElement;
                if (root == null || root.Name != "Settings") throw new InvalidDataException("Invalid settings file.");
                int seconds = Number(root,"Seconds",15);
                int mode = Number(root,"Mode",0);
                int key = Number(root,"Hotkey",s.Hotkey);
                int talk = Number(root,"TalkKey",s.TalkKey);
                if (seconds >= 1 && seconds <= 120) s.Seconds = seconds;
                if (mode >= 0 && mode <= 2) s.Mode = mode;
                if (Shortcuts.Valid(key,false)) s.Hotkey = key;
                if (Shortcuts.Valid(talk,true) && talk != s.Hotkey) s.TalkKey = talk;
                if (s.TalkKey == s.Hotkey) s.TalkKey = 0x42;
                s.Separate = Flag(root,"Separate",true);
                s.StartWithWindows = Flag(root,"StartWithWindows",true);
                s.Paused = Flag(root,"Paused",false);
                if (root["Device"] != null && !String.IsNullOrWhiteSpace(root["Device"].InnerText))
                    s.Device = root["Device"].InnerText;
                if (root["Folder"] != null && Path.IsPathRooted(root["Folder"].InnerText))
                    s.Folder = root["Folder"].InnerText;
            }
            catch (Exception e)
            {
                s.Warning = "Could not read all settings. " + e.Message;
                return s;
            }
            if (migrating)
            {
                try { s.Save(); }
                catch (Exception e) { s.Warning = "Could not save settings. " + e.Message; }
            }
            return s;
        }

        public void Save()
        {
            string path = StoragePath;
            // A live hardware probe creates an in-memory profile with no storage.
            if (path == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = File.Create(tmp)) new XmlSerializer(typeof(Settings)).Serialize(file, this);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                Warning = null;
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    internal static class Shortcuts
    {
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vkey);

        public static bool Register(IntPtr window, int id, int combo)
        {
            return Valid(combo, false) && RegisterHotKey(window, id, (uint)(0x4000 | combo >> 8), (uint)(combo & 255));
        }

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        // Poll only the assigned push-to-talk chord, only when its mic is open.
        public static bool Held(int combo)
        {
            return Down(combo & 255) && ((combo & 256) == 0 || Down(0x12)) &&
                ((combo & 512) == 0 || Down(0x11)) && ((combo & 1024) == 0 || Down(0x10));
        }

        public static bool Valid(int combo, bool talk)
        {
            if (combo <= 0 || combo > 2047) return false;
            int key = combo & 255;
            if (talk && key >= 4 && key <= 6) return true;
            if (key < 8 || key == 27 || key == 91 || key == 92 || key == 93 || key == 255 ||
                (key >= 16 && key <= 18) || (key >= 160 && key <= 165)) return false;
            if (!talk && key == 123) return false; // F12 is reserved by Windows.
            return KeyInterop.KeyFromVirtualKey(key) != Key.None;
        }

        public static int WithModifiers(int vk)
        {
            var m = Keyboard.Modifiers;
            return vk | ((int)m & 7) << 8;
        }

        public static string Label(int combo)
        {
            int key = combo & 255;
            string name = key == 4 ? "Middle mouse" : key == 5 ? "Mouse 4" : key == 6 ? "Mouse 5" :
                key >= 48 && key <= 57 ? ((char)key).ToString() : KeyInterop.KeyFromVirtualKey(key).ToString();
            return ((combo & 512) != 0 ? "Ctrl + " : "") + ((combo & 256) != 0 ? "Alt + " : "") +
                ((combo & 1024) != 0 ? "Shift + " : "") + name;
        }
    }
}
