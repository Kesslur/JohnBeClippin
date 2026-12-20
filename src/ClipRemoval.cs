using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace JohnBeClippin
{
    // Bind the confirmation to a specific clip, even if saves refresh the list
    // while the question is on screen. Only move a complete, ordinary clip folder.
    internal sealed class ClipRemoval
    {
        static readonly Regex Label = new Regex(@"^Clip \d{4}-\d{2}-\d{2}  \d{2}-\d{2}-\d{2}\.\d{3}(?: \(\d+\))?$");
        static readonly Regex Cut = new Regex(@" - cut \d{2}-\d{2}-\d{2}-\d{3}$");
        readonly string folder;
        readonly string[] contents;
        internal readonly int Tracks;
        internal readonly int Mp3s;
        internal string Name { get { return Path.GetFileName(folder).Substring(5); } }

        // The editor also opens standalone imports and archived recordings.
        // Only offer to recycle a native clip directly in the active library.
        internal static bool CanOffer(Clip clip, string root)
        {
            if (clip.Imported || String.IsNullOrEmpty(clip.Folder) || String.IsNullOrEmpty(root)) return false;
            var path = Path.GetFullPath(clip.Folder).TrimEnd('\\');
            return Label.IsMatch(Path.GetFileName(path)) && IsChild(path,root);
        }

        internal ClipRemoval(Clip clip, string root)
        {
            if (clip.Imported) throw Unexpected();
            folder = Path.GetFullPath(clip.Folder).TrimEnd('\\');
            RequireChild(root);
            if (!Label.IsMatch(Path.GetFileName(folder))) throw Unexpected();
            int mp3s;
            contents = Inspect(out mp3s);
            Tracks = clip.Tracks.Length;
            Mp3s = mp3s;
            if (Tracks == 0 || contents.Count(x => x.StartsWith("Tracks\\",StringComparison.Ordinal)) != Tracks ||
                clip.Tracks.Any(p => !File.Exists(p))) throw Changed();
        }

        static bool IsChild(string path, string root)
        {
            var parent = Directory.GetParent(path);
            return parent != null && String.Equals(parent.FullName.TrimEnd('\\'),
                Path.GetFullPath(root).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
        }

        void RequireChild(string root)
        {
            if (!IsChild(folder,root))
                throw new IOException("The clips folder changed. Select the clip again.");
        }

        static IOException Unexpected()
        {
            return new IOException("This folder contains unexpected items. Review it in File Explorer before deleting.");
        }

        static IOException Changed()
        {
            return new IOException("This clip changed. Check the refreshed list and try again.");
        }

        static string Identity(FileSystemInfo item, string name)
        {
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0) throw Unexpected();
            var file = item as FileInfo;
            return name + "|" + item.CreationTimeUtc.Ticks + "|" + item.LastWriteTimeUtc.Ticks +
                   "|" + (file == null ? 0 : file.Length);
        }

        string[] Inspect(out int mp3s)
        {
            mp3s = 0;
            var top = new DirectoryInfo(folder);
            var tracks = new DirectoryInfo(Path.Combine(folder, "Tracks"));
            if (!top.Exists || !tracks.Exists) throw Changed();
            var items = new List<string> { Identity(top,"."), Identity(tracks,"Tracks") };
            var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in tracks.GetFileSystemInfos())
            {
                string name = Path.GetFileNameWithoutExtension(item.Name);
                if (!(item is FileInfo) || !item.Name.EndsWith(".wav",StringComparison.OrdinalIgnoreCase) ||
                    !(name == "PC audio" || name == "Full mix" || name == "Microphone" ||
                      name.StartsWith("App - ",StringComparison.Ordinal))) throw Unexpected();
                items.Add(Identity(item,"Tracks\\" + item.Name));
                stems.Add(name);
            }
            foreach (var item in top.GetFileSystemInfos())
            {
                if (item is DirectoryInfo && item.Name == "Tracks") continue;
                if (item is FileInfo && item.Name == Clip.MicStatusFile)
                {
                    var issue = Clip.ReadMicStatus((FileInfo)item);
                    if (issue == MicIssue.None || stems.Contains("Microphone") || stems.Contains("Full mix"))
                        throw Unexpected();
                    items.Add(Identity(item,item.Name) + "|" + issue);
                    continue;
                }
                string name = Path.GetFileNameWithoutExtension(item.Name);
                if (!(item is FileInfo) || !item.Name.EndsWith(".mp3",StringComparison.OrdinalIgnoreCase) ||
                    !(stems.Contains(name) || stems.Contains(Cut.Replace(name,"")) ||
                      (name.StartsWith("Mix - cut ", StringComparison.Ordinal) && Cut.Replace(name,"") == "Mix"))) throw Unexpected();
                items.Add(Identity(item,item.Name));
                mp3s++;
            }
            items.Sort(StringComparer.Ordinal);
            return items.ToArray();
        }

        internal void Execute(string root, Action<string> recycle)
        {
            RequireChild(root);
            int mp3s;
            if (!contents.SequenceEqual(Inspect(out mp3s))) throw Changed();
            recycle(folder);
        }
    }
}
