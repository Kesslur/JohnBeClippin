using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        void SetupOpenClip()
        {
            On("OpenClip", PickClip);
            Window.AllowDrop = true;
            Window.PreviewDragOver += delegate(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled = true;
                e.Effects = CanOpenClip() ? DragDropEffects.Copy : DragDropEffects.None;
            };
            Window.PreviewDrop += delegate(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled = true;
                if (!CanOpenClip()) return;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                OpenFiles(files);
            };
        }

        bool CanOpenClip()
        {
            return destination == null && !closing && !quitAfterWrite && binding == 0 && deleteRequest == null &&
                Find<Grid>("Options").Visibility != Visibility.Visible;
        }

        string PickAudioFile(string title)
        {
            var files = PickAudioFiles(title,false);
            return files == null ? null : files[0];
        }

        string[] PickAudioFiles(string title, bool multiple)
        {
            var picker = new OpenFileDialog
            {
                Title = title, Multiselect = multiple, CheckFileExists = true, RestoreDirectory = true,
                Filter = "Audio files|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.wma|MP3 files|*.mp3|WAV files|*.wav"
            };
            return picker.ShowDialog(Window) == true ? picker.FileNames : null;
        }

        void PickClip()
        {
            if (!CanOpenClip()) return;
            try
            {
                OpenFiles(PickAudioFiles("Open one clip or select synchronized audio tracks",true));
            }
            catch (Exception e) { Toast(e.Message); }
        }

        static string AudioPath(string selection)
        {
            string path = Path.GetFullPath(selection);
            if (!File.Exists(path)) throw new FileNotFoundException("Choose an existing audio file.");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".wav" && ext != ".mp3" && ext != ".m4a" && ext != ".aac" && ext != ".flac" && ext != ".wma")
                throw new InvalidDataException("Choose a WAV, MP3, M4A, AAC, FLAC or WMA file.");
            return path;
        }

        internal void OpenFiles(string[] files)
        {
            if (!CanOpenClip() || files == null || files.Length == 0) return;
            if (files.Length == 1) { OpenClip(files[0]); return; }
            try
            {
                if (files.Length > 16) throw new InvalidDataException("Choose up to 16 synchronized files.");
                var paths = files.Select(AudioPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var folder = new FileInfo(paths[0]).Directory;
                // Reopen a native recording as a unit to retain its PC/app overlap rules.
                if (folder.Name.Equals("Tracks", StringComparison.OrdinalIgnoreCase) &&
                    folder.Parent != null && folder.Parent.Name.StartsWith("Clip ", StringComparison.OrdinalIgnoreCase) &&
                    paths.All(p => String.Equals(Path.GetDirectoryName(p),folder.FullName,StringComparison.OrdinalIgnoreCase) &&
                        Path.GetExtension(p).Equals(".wav",StringComparison.OrdinalIgnoreCase) && IsOriginal(p)))
                {
                    OpenClip(folder.FullName);
                    return;
                }
                Edit(new Clip { Folder = folder.FullName, Tracks = paths, Imported = true });
            }
            catch (Exception e) { Toast(e.Message); }
        }

        // Dropping a whole recording or opening an original under its Tracks
        // folder restores the synchronized lanes, including older recordings
        // outside the recent list. Standalone files never enter the delete list.
        internal void OpenClip(string selection)
        {
            if (!CanOpenClip()) return;
            try
            {
                string path = Path.GetFullPath(selection);
                if (Directory.Exists(path))
                {
                    var folder = new DirectoryInfo(path);
                    if (folder.Name.Equals("Tracks",StringComparison.OrdinalIgnoreCase)) folder = folder.Parent;
                    if (folder == null || !Directory.Exists(Path.Combine(folder.FullName,"Tracks")))
                        throw new InvalidDataException("Drop an audio file or a recording folder that contains Tracks.");
                    var recording = Clip.Load(folder.FullName);
                    if (recording == null) throw new InvalidDataException("No WAV tracks in this recording.");
                    Edit(recording);
                    return;
                }
                path = AudioPath(path);
                string ext = Path.GetExtension(path).ToLowerInvariant();
                var parent = new FileInfo(path).Directory;
                if (ext == ".wav" && parent.Name.Equals("Tracks",StringComparison.OrdinalIgnoreCase) &&
                    parent.Parent != null && parent.Parent.Name.StartsWith("Clip ",StringComparison.OrdinalIgnoreCase) &&
                    IsOriginal(path))
                {
                    var recording = Clip.Load(parent.Parent.FullName);
                    if (recording != null)
                    {
                        recording.Requested = path;
                        Edit(recording);
                        return;
                    }
                }
                Edit(new Clip { Folder = parent.FullName, Tracks = new[] { path }, Imported = true });
            }
            catch (Exception e) { Toast(e.Message); }
        }

        static bool IsOriginal(string path)
        {
            try
            {
                using (var f = new BinaryReader(File.OpenRead(path))) Clips.ValidateWave(f);
                return true;
            }
            catch (InvalidDataException) { return false; }
            catch (EndOfStreamException) { return false; }
        }
    }
}
