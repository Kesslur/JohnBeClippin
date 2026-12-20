using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace JohnBeClippin
{
    // Discord Phoenix saves its default PTT separately from custom keybinds.
    // Read only the voice preference in the standard desktop profile. This is
    // an optional local format, so anything unknown must leave the gate closed.
    internal sealed class DiscordShortcut
    {
        [DataContract]
        sealed class Preferences
        {
            [DataMember(Name="desktop.voice")] public string Voice { get; set; }
        }

        [DataContract]
        sealed class VoiceSettings
        {
            [DataMember(Name="push_to_talk")] public object Enabled { get; set; }
            [DataMember(Name="ptt_keys")] public object[] Keys { get; set; }
        }

        readonly string path;
        long timestamp = -1, length;
        int last;

        internal DiscordShortcut(string roaming)
        {
            path = Path.Combine(roaming, "discord", "phoenix", "roaming_prefs.json");
        }

        // Called on the existing device discovery worker, never an audio callback.
        // Only deserialize on change. Do not copy prefs or log their contents.
        internal int Read()
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length <= 0 || file.Length > 512 * 1024)
                {
                    timestamp = -1;
                    return 0;
                }
                if (timestamp == file.LastWriteTimeUtc.Ticks && length == file.Length) return last;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                                                   FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length != file.Length) return 0;
                    var prefs = ReadJson<Preferences>(stream);
                    last = 0;
                    if (prefs != null && !String.IsNullOrWhiteSpace(prefs.Voice))
                    {
                        using (var data = new MemoryStream(Encoding.UTF8.GetBytes(prefs.Voice)))
                        {
                            var voice = ReadJson<VoiceSettings>(data);
                            // Untyped members avoid converting malformed JSON (e.g. [2])
                            // into a different valid shortcut (the keyboard digit "2").
                            if (voice != null && Object.Equals(voice.Enabled, true) && voice.Keys != null &&
                                voice.Keys.Length <= 4)
                                last = Parse(Array.ConvertAll(voice.Keys, value => value as string));
                        }
                    }
                }
                timestamp = file.LastWriteTimeUtc.Ticks;
                length = file.Length;
                return last;
            }
            catch (Exception)
            {
                // A concurrent write or an incompatible version is not an audio failure.
                timestamp = -1;
                return 0;
            }
        }

        static T ReadJson<T>(Stream source)
        {
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(source);
        }

        internal static int Parse(string[] keys)
        {
            if (keys == null || keys.Length == 0 || keys.Length > 4) return 0;
            int modifiers = 0, sides = 0, key = 0;
            foreach (string raw in keys)
            {
                if (String.IsNullOrEmpty(raw) || raw.Length > 32) return 0;
                string name = raw.Trim().ToLowerInvariant().Replace("_","").Replace(" ","");
                int code = VirtualKey(name);
                if (code == 0) return 0;
                if (keys.Length > 1 && Shortcuts.IsModifier(code))
                {
                    int flag = code == 16 || code == 160 || code == 161 ? 1024 :
                               code == 17 || code == 162 || code == 163 ? 512 : 256;
                    if ((modifiers & flag) != 0) return 0;
                    modifiers |= flag;
                    sides |= Shortcuts.SideFlag(code);
                }
                else
                {
                    if (key != 0) return 0;
                    key = code;
                }
            }
            return Shortcuts.Valid(key | modifiers, true) ? key | modifiers | sides : 0;
        }

        static int VirtualKey(string name)
        {
            if (name.Length == 4 && name.StartsWith("key", StringComparison.Ordinal)) name = name.Substring(3);
            if (name.Length == 6 && name.StartsWith("digit", StringComparison.Ordinal)) name = name.Substring(5);
            if (name.Length == 1)
            {
                char c = name[0];
                if (c >= 'a' && c <= 'z') return Char.ToUpperInvariant(c);
                if (c >= '0' && c <= '9') return c;
            }
            int n;
            if (name.StartsWith("f", StringComparison.Ordinal) && Int32.TryParse(name.Substring(1), out n)
                && n >= 1 && n <= 24 && name == "f" + n) return 111 + n;
            if (name.Length == 7 && name.StartsWith("numpad", StringComparison.Ordinal)
                && name[6] >= '0' && name[6] <= '9') return 96 + name[6] - '0';
            switch (name)
            {
                // Phoenix uses zero-based mouse indices. Windows VKs are 4, 5, 6.
                case "mouse2": case "middlemouse": return 4;
                case "mouse3": case "xbutton1": return 5;
                case "mouse4": case "xbutton2": return 6;
                case "shift": return 16;
                case "ctrl": case "control": return 17;
                case "alt": return 18;
                case "lshift": case "leftshift": case "shiftleft": return 160;
                case "rshift": case "rightshift": case "shiftright": return 161;
                case "lctrl": case "leftctrl": case "lcontrol": case "leftcontrol": case "controlleft": return 162;
                case "rctrl": case "rightctrl": case "rcontrol": case "rightcontrol": case "controlright": return 163;
                case "lalt": case "leftalt": case "altleft": case "lmenu": return 164;
                case "ralt": case "rightalt": case "altright": case "rmenu": return 165;
                case "backspace": case "back": return 8;
                case "tab": return 9;
                case "return": case "enter": return 13;
                case "pause": return 19;
                case "capslock": case "capital": return 20;
                case "space": case "spacebar": return 32;
                case "pageup": case "prior": return 33;
                case "pagedown": case "next": return 34;
                case "end": return 35;
                case "home": return 36;
                case "left": case "arrowleft": return 37;
                case "up": case "arrowup": return 38;
                case "right": case "arrowright": return 39;
                case "down": case "arrowdown": return 40;
                case "insert": return 45;
                case "delete": return 46;
                case "multiply": case "numpadmultiply": return 106;
                case "add": case "numpadadd": return 107;
                case "subtract": case "numpadsubtract": return 109;
                case "decimal": case "numpaddecimal": return 110;
                case "divide": case "numpaddivide": return 111;
                case "numlock": return 144;
                case "scrolllock": case "scroll": return 145;
                case "semicolon": case "oem1": return 186;
                case "equal": case "oemplus": return 187;
                case "comma": case "oemcomma": return 188;
                case "minus": case "oemminus": return 189;
                case "period": case "oemperiod": return 190;
                case "slash": case "oem2": return 191;
                case "backquote": case "grave": case "oem3": return 192;
                case "bracketleft": case "oem4": return 219;
                case "backslash": case "oem5": return 220;
                case "bracketright": case "oem6": return 221;
                case "quote": case "oem7": return 222;
                default: return 0;
            }
        }
    }
}
