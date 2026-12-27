using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace JohnBeClippin
{
    // Stored as one byte after the JBC1 marker. Never persist device names,
    // key bindings, error strings or samples from outside a hold.
    internal enum MicIssue : byte { None = 0, NoHold = 1, HeldSilent = 2, OpenSilent = 3, Unavailable = 4 }

    internal sealed class Clip
    {
        internal const string MicStatusFile = "JohnBeClippin.mic";
        const int MicMagic = 0x3143424A; // JBC1, little-endian
        internal MicIssue MicStatus;
        internal string MicNotice
        {
            get
            {
                switch (MicStatus)
                {
                    case MicIssue.NoHold:
                        return "No mic track. JohnBeClippin did not detect push to talk during this clip.";
                    case MicIssue.HeldSilent:
                        return "Push to talk was held, but the mic was silent. Check the selected input and mute switch.";
                    case MicIssue.OpenSilent:
                        return "Open mic picked up no sound. Check the selected input and mute switch.";
                    case MicIssue.Unavailable:
                        return "The microphone was unavailable when you saved. Check the input and Windows microphone permissions.";
                    default: return null;
                }
            }
        }

        public string Folder;
        public string[] Tracks;
        public string Warning;
        public bool Imported;
        public string Requested;
        public string Title { get { return Path.GetFileName(Folder); } }
        public string MainMp3 { get { return Path.Combine(Folder, FileName(Tracks[0]) + ".mp3"); } }
        public static string FileName(string wave) { return Path.GetFileNameWithoutExtension(wave); }

        internal static MicIssue ReadMicStatus(FileInfo file)
        {
            try
            {
                if (!file.Exists || file.Length != 5 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    return MicIssue.None;
                using (var reader = new BinaryReader(file.OpenRead()))
                {
                    if (reader.ReadInt32() != MicMagic) return MicIssue.None;
                    var issue = (MicIssue)reader.ReadByte();
                    return issue >= MicIssue.NoHold && issue <= MicIssue.Unavailable && reader.BaseStream.Length == 5
                        ? issue : MicIssue.None;
                }
            }
            catch (IOException) { return MicIssue.None; }
            catch (UnauthorizedAccessException) { return MicIssue.None; }
        }

        internal void NoteMissingMic(Take take)
        {
            if (take.MicMode != 1 && take.MicMode != 2) return;
            MicStatus = take.MicUnavailable ? MicIssue.Unavailable :
                take.MicMode == 1 ? MicIssue.OpenSilent : take.MicHeld ? MicIssue.HeldSilent : MicIssue.NoHold;
            if (MicStatus == MicIssue.HeldSilent || MicStatus == MicIssue.Unavailable)
                Warning = "Clip saved. " + MicNotice;

            // The optional note must never block delivery of the audio.
            try
            {
                using (var file = new FileStream(Path.Combine(Folder,MicStatusFile),FileMode.CreateNew,FileAccess.Write))
                using (var writer = new BinaryWriter(file))
                {
                    writer.Write(MicMagic);
                    writer.Write((byte)MicStatus);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static Clip Load(string path)
        {
            var files = Directory.GetFiles(Path.Combine(path, "Tracks"), "*.wav")
                .OrderBy(f => FileName(f) == "Full mix" ? 0 : FileName(f) == "PC audio" ? 1 : 2)
                .ThenBy(f => f).ToArray();
            if (files.Length == 0) return null;
            var clip = new Clip { Folder = path, Tracks = files };
            if (!files.Any(f => FileName(f) == "Microphone" || FileName(f) == "Full mix"))
                clip.MicStatus = ReadMicStatus(new FileInfo(Path.Combine(path,MicStatusFile)));
            return clip;
        }

        public static Clip[] Recent(string folder)
        {
            return new ClipLibrary(folder).Recent();
        }

        internal bool InLibrary(string root)
        {
            if (Imported || String.IsNullOrEmpty(Folder) || String.IsNullOrEmpty(root)) return false;
            var dir = new DirectoryInfo(Folder);
            return dir.Name.StartsWith("Clip ",StringComparison.OrdinalIgnoreCase) && dir.Parent != null &&
                String.Equals(dir.Parent.FullName.TrimEnd('\\'),Path.GetFullPath(root).TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
        }

        internal string DisplayTime(bool precise = false)
        {
            var name = Path.GetFileName(Folder.TrimEnd('\\','/')).Substring(5);
            DateTime time;
            if (!DateTime.TryParseExact(name,"yyyy-MM-dd  HH-mm-ss.fff",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out time)) return name;
            return (time.Date == DateTime.Today ? "Today" : time.ToString("MMM d")) +
                "  ·  " + time.ToString(precise ? "h:mm:ss.fff tt" : "h:mm:ss tt");
        }
    }

    // Keep only sorted folder names. The dashboard loads 40 rows and the
    // editor looks up adjacent recordings without opening their audio.
    internal sealed class ClipLibrary
    {
        readonly string root;
        readonly string[] folders;

        internal ClipLibrary(string root)
        {
            this.root = root;
            folders = Directory.Exists(root) ? Directory.GetDirectories(root,"Clip *") : new string[0];
            Array.Sort(folders,StringComparer.OrdinalIgnoreCase);
        }

        IEnumerable<Clip> From(int index, int step)
        {
            for (int i = index; i >= 0 && i < folders.Length; i += step)
            {
                Clip clip;
                try { clip = Clip.Load(folders[i]); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (clip != null) yield return clip;
            }
        }

        const int RecentLimit = 40;

        internal Clip[] Recent()
        {
            return From(folders.Length-1,-1).Take(RecentLimit).ToArray();
        }

        // The recent scan already checked everything down to its last valid
        // recording. Older folders only need a matching WAV, not a full Clip.
        internal int OlderFolders(Clip[] recent)
        {
            return recent.Length < RecentLimit ? 0 :
                Array.BinarySearch(folders,recent[recent.Length-1].Folder,StringComparer.OrdinalIgnoreCase);
        }

        internal int CountOlder(int before, Func<bool> stale)
        {
            int count = 0;
            for (int i = 0; i < before && !stale(); ++i)
            {
                try
                {
                    if (Directory.EnumerateFiles(Path.Combine(folders[i],"Tracks"),"*.wav").Any()) ++count;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return count;
        }

        internal Clip Adjacent(Clip clip, bool older)
        {
            string key = Path.Combine(root,Path.GetFileName(clip.Folder.TrimEnd('\\','/')));
            int i = Array.BinarySearch(folders,key,StringComparer.OrdinalIgnoreCase);
            // After deletion the insertion point still separates older clips
            // from newer ones, even if another recording arrived during confirmation.
            int start = i < 0 ? ~i - (older ? 1 : 0) : i + (older ? -1 : 1);
            return From(start,older ? -1 : 1).FirstOrDefault();
        }
    }

    internal static class Clips
    {
        public const int Limit = History.Rate * 10;
        // Automatic MP3s and the Discord preset leave room for encoder padding.
        public const int DiscordLimit = History.Rate * 49 / 10;
        const int Rate = History.Rate;
        static readonly object Encoder = new object();

        static string SafeName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (name.Length > 48) name = name.Substring(0, 48);
            return "App - " + name.Trim().TrimEnd('.');
        }

        public static bool Audible(short[] audio)
        {
            if (audio == null) return false;
            for (int i = 0; i < audio.Length; i++)
                if (audio[i] > 2 || audio[i] < -2) return true;
            return false;
        }

        // Find the peak before scaling so the result matches the usual
        // normalized sum without allocating a five-minute array of integers.
        // On save, output may be one of the already-written private snapshots.
        static void MixPair(short[] a, short[] b, short[] output)
        {
            int peak = 32767;
            for (int i = 0; i < a.Length; i++)
                peak = Math.Max(peak, Math.Abs(a[i] + b[i]));
            double gain = 32767.0 / peak;
            for (int i = 0; i < a.Length; i++)
                output[i] = (short)((a[i] + b[i]) * gain);
        }

        public static short[] Mix(IList<short[]> sources)
        {
            if (sources.Count == 1) return sources[0];
            int length = sources[0].Length;
            if (sources.Count == 2)
            {
                var result = new short[length];
                MixPair(sources[0],sources[1],result);
                return result;
            }
            int[] sum = new int[length];
            foreach (var data in sources)
                for (int i = 0; i < length; i++) sum[i] += data[i];
            return Normalize(sum);
        }

        static short[] Normalize(int[] sum)
        {
            int peak = 32767;
            for (int i = 0; i < sum.Length; i++) peak = Math.Max(peak, Math.Abs(sum[i]));
            double gain = 32767.0 / peak;
            short[] result = new short[sum.Length];
            for (int i = 0; i < sum.Length; i++) result[i] = (short)(sum[i] * gain);
            return result;
        }

        static short[] Snapshot(Channel c, Take take)
        {
            var data = take.Read(c);
            return Audible(data) ? data : null;
        }

        // Only the short, faded selections need to stay in memory until
        // the MP3 pass. Delay creating the directory until a source is audible.
        static void Stage(string folder, Dictionary<string,short[]> cuts, string name, short[] data)
        {
            if (cuts.Count == 0) Directory.CreateDirectory(folder);
            WriteWave(Path.Combine(folder, name + ".wav"),data);
            int start = AutoStart(data);
            cuts.Add(name,Selection(data,start,Math.Min(DiscordLimit,data.Length/2-start)));
        }

        static short[] StageApps(Take take, string folder, Dictionary<string,short[]> cuts, bool needPc)
        {
            short[] single = null;
            int[] sum = null;
            foreach (var channel in take.Apps)
            {
                var data = Snapshot(channel,take);
                if (data == null) continue;
                string name = SafeName(channel.Name);
                string key = name;
                for (int i = 2; cuts.ContainsKey(key); i++) key = name + " (" + i + ")";
                Stage(folder,cuts,key,data);

                // With no PC loopback, build its fallback from the app tracks.
                // Preserve a single track exactly and normalize multiple apps
                // only once, after all their samples have been added.
                if (!needPc) continue;
                if (sum == null)
                {
                    if (single == null) { single = data; continue; }
                    sum = new int[data.Length];
                    for (int i = 0; i < sum.Length; i++) sum[i] = single[i];
                    single = null;
                }
                for (int i = 0; i < sum.Length; i++) sum[i] += data[i];
            }
            return sum == null ? single : Normalize(sum);
        }

        public static Clip Save(Take take, string root)
        {
            // Wait for in-flight capture packets, but always cut at the keypress.
            Thread.Sleep(90);
            string label = "Clip " + take.Time.ToString("yyyy-MM-dd  HH-mm-ss.fff", CultureInfo.InvariantCulture);
            // The library only sees complete saves. Keep in-progress files beside
            // their final destination so a single rename publishes the whole set.
            string pending = Path.Combine(root, ".jbc-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(pending, "Tracks");
            var cuts = new Dictionary<string,short[]>(StringComparer.OrdinalIgnoreCase);
            var pc = Snapshot(take.Pc,take);
            var mic = Snapshot(take.Mic,take);
            bool fallback = pc == null;
            if (fallback) pc = StageApps(take,folder,cuts,true);
            if (pc == null && mic == null)
                throw new InvalidOperationException("No sound in this window. Play audio or check your sources.");
            if (pc != null) Stage(folder,cuts,"PC audio",pc);
            if (mic != null) Stage(folder,cuts,"Microphone",mic);
            if (pc != null && mic != null)
            {
                MixPair(pc,mic,pc);
                Stage(folder,cuts,"Full mix",pc);
            }
            if (!fallback) StageApps(take,folder,cuts,false);

            var clip = Clip.Load(pending);
            if (mic == null) clip.NoteMissingMic(take);
            foreach (string file in clip.Tracks)
            {
                string name = Clip.FileName(file);
                try
                {
                    WriteMp3(Path.Combine(pending, name + ".mp3"),cuts[name]);
                }
                catch (Exception e)
                {
                    clip.Warning = "WAVs saved. MP3 export failed. " + e.Message;
                    break;
                }
            }
            // Directory.Move fails if a simultaneous writer won this name.
            // Never open another take's directory for writing.
            for (int n = 1; ; n++)
            {
                string path = Path.Combine(root,n == 1 ? label : label + " (" + n + ")");
                if (Directory.Exists(path) || File.Exists(path)) continue;
                try { Directory.Move(pending,path); }
                catch (IOException)
                {
                    if (Directory.Exists(path) || File.Exists(path)) continue;
                    throw;
                }
                clip.Folder = path;
                clip.Tracks = clip.Tracks.Select(f => Path.Combine(path,"Tracks",Path.GetFileName(f))).ToArray();
                return clip;
            }
        }

        // Leave a short tail after the final sound so reaction time doesn't
        // consume most of the five-second Soundboard window.
        public static int AutoStart(short[] audio)
        {
            int count = audio.Length / 2;
            if (count <= DiscordLimit) return 0;
            for (int i = count - 1; i >= 0; i--)
                if (Math.Abs((int)audio[i * 2]) > 32 || Math.Abs((int)audio[i * 2 + 1]) > 32)
                    return AutoStart(count, i);
            return AutoStart(count, -1);
        }

        internal static int AutoStart(int count, int lastSound, int limit = DiscordLimit)
        {
            int end = lastSound < 0 ? count : Math.Min(count, lastSound + Rate / 10);
            return Math.Max(0, end - limit);
        }

        public static short[] Selection(short[] data, int start, int length)
        {
            if (length <= 0 || start < 0 || length > Limit || start > data.Length / 2 - length)
                throw new ArgumentException("Select up to 10 seconds of audio.");
            short[] samples = new short[length * 2];
            Buffer.BlockCopy(data, start * 4, samples, 0, length * 4);
            FadeEdges(samples,0,length,length);
            return samples;
        }

        // Shared by streaming preview and the materialized MP3 selection.
        internal static void FadeEdges(short[] samples, int start, int count, int length)
        {
            int fade = Math.Min(Rate / 250, length / 2);
            if (start >= fade && start + count <= length - fade) return;
            for (int i = 0; i < count; i++)
            {
                int distance = Math.Min(start+i,length-1-start-i);
                if (distance >= fade) continue;
                samples[i*2] = (short)(samples[i*2] * distance / fade);
                samples[i*2+1] = (short)(samples[i*2+1] * distance / fade);
            }
        }

        public static void Export(string file, short[] data, int start, int length, int db = 0)
        {
            var samples = Selection(data,start,length);
            ClipGain.Apply(samples,db);
            WriteMp3(file,samples);
        }

        static void WriteMp3(string file, short[] samples)
        {
            string temp = Path.Combine(Path.GetDirectoryName(file), Guid.NewGuid().ToString("N") + ".mp3");
            try
            {
                lock (Encoder) Mp3.Write(temp, samples);
                if (new FileInfo(temp).Length > 512000)
                    throw new IOException("Encoded file exceeds Discord's size limit.");
                File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static void Header(BinaryWriter w, int bytes)
        {
            w.Write(0x46464952); w.Write(36 + bytes); w.Write(0x45564157);
            w.Write(0x20746D66); w.Write(16); w.Write((short)1); w.Write((short)2);
            w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write(0x61746164); w.Write(bytes);
        }

        public static void WriteWave(string path, short[] samples)
        {
            using (var f = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
            {
                int size = samples.Length * 2;
                Header(f, size);
                byte[] chunk = new byte[65536];
                for (int pos = 0; pos < size; pos += chunk.Length)
                {
                    int bytes = Math.Min(chunk.Length, size - pos);
                    Buffer.BlockCopy(samples, pos, chunk, 0, bytes);
                    f.Write(chunk, 0, bytes);
                }
            }
        }

        public static MemoryStream Preview(short[] data)
        {
            byte[] bytes = new byte[44 + data.Length * 2];
            var stream = new MemoryStream(bytes);
            Header(new BinaryWriter(stream), data.Length * 2);
            Buffer.BlockCopy(data, 0, bytes, 44, data.Length * 2);
            stream.Position = 0;
            return stream;
        }

        // Native recordings have a fixed WAV layout. Imported files use AudioFile.
        public static short[] ReadWave(string path)
        {
            using (var f = new BinaryReader(File.OpenRead(path)))
            {
                int size = ValidateWave(f);
                var data = new short[size / 2];
                Buffer.BlockCopy(f.ReadBytes(size), 0, data, 0, size);
                return data;
            }
        }

        internal static int ValidateWave(BinaryReader f)
        {
            if (f.ReadInt32() != 0x46464952 || f.ReadInt32() != f.BaseStream.Length - 8 ||
                f.ReadInt32() != 0x45564157 || f.ReadInt32() != 0x20746D66 || f.ReadInt32() != 16 ||
                f.ReadInt16() != 1 || f.ReadInt16() != 2 || f.ReadInt32() != Rate ||
                f.ReadInt32() != Rate * 4 || f.ReadInt16() != 4 || f.ReadInt16() != 16 ||
                f.ReadInt32() != 0x61746164)
                throw new InvalidDataException("Expected a JohnBeClippin stereo WAV.");
            int size = f.ReadInt32();
            if (size <= 0 || size % 4 != 0 || size > History.MaxSeconds * Rate * 4 || size != f.BaseStream.Length - 44)
                throw new InvalidDataException("Invalid recording length.");
            return size;
        }
    }
}
