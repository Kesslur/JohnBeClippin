using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using System.Windows.Input;

namespace JohnClipper
{
    public sealed class Settings
    {
        public int Seconds = 15;
        public int Hotkey = 0x77; // F8
        public int TalkKey = 0x56; // V
        public int Mode;
        public bool Separate = true;
        public string Device;
        public string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "JohnClipper");

        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JohnClipper", "Settings.xml"); }
        }

        public static Settings Load()
        {
            try
            {
                using (var file = XmlReader.Create(FilePath, new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 32768 }))
                {
                    var s = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(file);
                    if (s.Seconds < 1 || s.Seconds > 120 || s.Mode < 0 || s.Mode > 2 ||
                        !Shortcuts.Valid(s.Hotkey, false) || !Shortcuts.Valid(s.TalkKey, true) ||
                        s.Hotkey == s.TalkKey || String.IsNullOrWhiteSpace(s.Folder) || !Path.IsPathRooted(s.Folder))
                        return new Settings();
                    if (String.IsNullOrEmpty(s.Device)) s.Device = null;
                    return s;
                }
            }
            catch (Exception) { return new Settings(); }
        }

        public void Save()
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".new";
            using (var file = File.Create(tmp)) new XmlSerializer(typeof(Settings)).Serialize(file, this);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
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
