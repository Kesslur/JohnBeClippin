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
        public int Hotkey = 0x24; // Home
        public int TalkKey; // In-game. Preserve the original XML field on upgrade.
        public int DiscordKey; // Manual shortcut only. Auto reads the current Discord setting.
        public bool DiscordAuto = true;
        public bool DiscordEnabled = true;
        public bool GameEnabled = true;
        internal bool NeedsFolder;
        public int Mode;
        public bool Separate = true;
        public bool StartWithWindows = true;
        public bool CheckAtStartup = true;
        public bool Paused;
        public int WindowWidth, WindowHeight;
        public bool WindowMaximized;
        public string Device;
        public string SaveSound = "Prism";
        public string CustomSound;
        public int SoundVolume = 70;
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
            if (!File.Exists(source))
            {
                // No persisted preferences until the first folder choice is confirmed.
                s.NeedsFolder = true;
                return s;
            }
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
                int talk = Number(root,"TalkKey",0);
                int discord = Number(root,"DiscordKey",0);
                if (seconds >= 1 && seconds <= History.MaxSeconds) s.Seconds = seconds;
                if (mode >= 0 && mode <= 2) s.Mode = mode;
                if (Shortcuts.Valid(key,false)) s.Hotkey = key;
                if (Shortcuts.Valid(talk,true) && talk != s.Hotkey) s.TalkKey = talk;
                s.DiscordAuto = Flag(root,"DiscordAuto",true);
                s.DiscordEnabled = Flag(root,"DiscordEnabled",true);
                s.GameEnabled = Flag(root,"GameEnabled",true);
                if (Shortcuts.Valid(discord,true) && discord != s.Hotkey) s.DiscordKey = discord;
                s.Separate = Flag(root,"Separate",true);
                s.StartWithWindows = Flag(root,"StartWithWindows",true);
                s.CheckAtStartup = Flag(root,"CheckAtStartup",true);
                s.Paused = Flag(root,"Paused",false);
                s.WindowWidth = Number(root,"WindowWidth",0);
                s.WindowHeight = Number(root,"WindowHeight",0);
                s.WindowMaximized = Flag(root,"WindowMaximized",false);
                int volume = Number(root,"SoundVolume",s.SoundVolume);
                if (volume >= 0 && volume <= 100) s.SoundVolume = volume;
                if (root["CustomSound"] != null)
                {
                    string file = root["CustomSound"].InnerText;
                    if (!String.IsNullOrWhiteSpace(file) && file.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
                        Path.IsPathRooted(file)) s.CustomSound = file;
                }
                if (root["SaveSound"] != null)
                {
                    string sound = root["SaveSound"].InnerText;
                    if (sound == "Chime") sound = "Prism";
                    else if (sound == "Pop") sound = "Arcade";
                    else if (sound == "Click") sound = "Shutter";
                    if (Array.IndexOf(ClipSound.Names,sound) >= 0 || sound == "Off" ||
                        (sound == "Custom" && s.CustomSound != null)) s.SaveSound = sound;
                }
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

        // An empty slot never polls the keyboard or opens the microphone gate.
        public static bool Held(int combo)
        {
            return combo != 0 && Down(combo & 255) && ModifiersHeld(combo,KeyDown);
        }

        static readonly Func<int,bool> KeyDown = Down;

        internal static bool ModifiersHeld(int combo, Func<int,bool> down)
        {
            return ((combo & 256) == 0 || down(ModifierKey(combo, 18))) &&
                ((combo & 512) == 0 || down(ModifierKey(combo, 17))) &&
                ((combo & 1024) == 0 || down(ModifierKey(combo, 16)));
        }

        // Discord can name a particular side of a modifier in a chord.
        // The six bits above the normal shortcut map to VK_LSHIFT through VK_RMENU.
        internal static int SideFlag(int vk) { return vk >= 160 && vk <= 165 ? 1 << (11 + vk - 160) : 0; }

        internal static int ModifierKey(int combo, int generic)
        {
            int left = 160 + (generic - 16) * 2;
            return (combo & SideFlag(left)) != 0 ? left :
                (combo & SideFlag(left + 1)) != 0 ? left + 1 : generic;
        }

        public static bool Conflicts(int save, int talk)
        {
            if (talk == 0) return false;
            int key = talk & 255;
            if (IsModifier(key))
            {
                int generic = key < 160 ? key : 16 + (key - 160) / 2;
                return (save & (1024 >> (generic - 16))) != 0;
            }
            // Saving with Ctrl+V would also open a mic bound to plain V.
            return key == (save & 255) && (save & talk & 1792) == (talk & 1792);
        }

        public static bool IsModifier(int vk)
        {
            return (vk >= 16 && vk <= 18) || (vk >= 160 && vk <= 165);
        }

        public static bool Valid(int combo, bool talk)
        {
            if (combo <= 0 || combo > 2047) return false;
            int key = combo & 255;
            if (talk && key >= 4 && key <= 6) return true;
            if (IsModifier(key)) return talk && combo == key;
            if (key < 8 || key == 27 || key == 91 || key == 92 || key == 93 || key == 255) return false;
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
            string name = key == 16 ? "Shift" : key == 17 ? "Ctrl" : key == 18 ? "Alt" :
                key == 164 ? "Left Alt" : key == 165 ? "Right Alt" : key == 4 ? "Middle mouse" : key == 5 ? "Mouse 4" : key == 6 ? "Mouse 5" :
                key >= 48 && key <= 57 ? ((char)key).ToString() : KeyInterop.KeyFromVirtualKey(key).ToString();
            return ((combo & 512) != 0 ? Label(ModifierKey(combo,17)) + " + " : "") +
                ((combo & 256) != 0 ? Label(ModifierKey(combo,18)) + " + " : "") +
                ((combo & 1024) != 0 ? Label(ModifierKey(combo,16)) + " + " : "") + name;
        }
    }
}
