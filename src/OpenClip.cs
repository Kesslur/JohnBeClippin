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
                if (files == null || files.Length != 1) { Toast("Drop one audio file or clip folder at a time."); return; }
                OpenClip(files[0]);
            };
        }

        bool CanOpenClip()
        {
            return !closing && !quitAfterWrite && binding == 0 && deleteRequest == null &&
                Find<Grid>("Options").Visibility != Visibility.Visible;
        }

        string PickAudioFile(string title)
        {
            var picker = new OpenFileDialog
            {
                Title = title, Multiselect = false, CheckFileExists = true, RestoreDirectory = true,
                Filter = "Audio files|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.wma|MP3 files|*.mp3|WAV files|*.wav"
            };
            return picker.ShowDialog(Window) == true ? picker.FileName : null;
        }

        void PickClip()
        {
            if (!CanOpenClip()) return;
            try
            {
                string file = PickAudioFile("Open an audio clip to trim");
                if (file != null) OpenClip(file);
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
                if (!File.Exists(path)) throw new FileNotFoundException("This file was moved or deleted.");
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext != ".wav" && ext != ".mp3" && ext != ".m4a" && ext != ".aac" && ext != ".flac" && ext != ".wma")
                    throw new InvalidDataException("Choose a WAV, MP3, M4A, AAC, FLAC or WMA file.");
                var parent = new FileInfo(path).Directory;
                if (ext == ".wav" && parent.Name.Equals("Tracks",StringComparison.OrdinalIgnoreCase) &&
                    parent.Parent != null && parent.Parent.Name.StartsWith("Clip ",StringComparison.OrdinalIgnoreCase) &&
                    IsOriginal(path))
                {
                    var recording = Clip.Load(parent.Parent.FullName);
                    if (recording != null)
                    {
                        recording.Tracks = recording.Tracks.OrderByDescending(
                            f => f.Equals(path,StringComparison.OrdinalIgnoreCase)).ToArray();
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
