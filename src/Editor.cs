using System;
using System.IO;
using System.Media;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace JohnClipper
{
    internal sealed partial class Shell
    {
        SoundPlayer player;
        MemoryStream stream;
        DispatcherTimer playTimer;
        Button playing;
        string currentPreview;
        short[] original;
        string source;
        Clip editing;
        Wave selection;
        TextBlock range;
        Button preview, export;
        Slider length;

        void StopPreview()
        {
            if (playTimer != null) { playTimer.Stop(); playTimer = null; }
            if (player != null) { player.Stop(); player.Dispose(); player = null; }
            if (stream != null) { stream.Dispose(); stream = null; }
            if (playing != null) { playing.Content = currentPreview == null ? "Preview" : "\uE768"; playing = null; }
            currentPreview = null;
        }

        void PlayClip(Clip clip, Button control)
        {
            if (currentPreview == clip.Folder) { StopPreview(); return; }
            try
            {
                var data = Clips.ReadWave(clip.Tracks[0]);
                int start = Clips.AutoStart(data);
                Play(Clips.Selection(data,start,Math.Min(Clips.Limit,data.Length / 2 - start)),control);
                control.Content = "\uE71A";
                currentPreview = clip.Folder;
            }
            catch (Exception e) { Toast(e.Message); }
        }

        void Play(short[] data, Button control)
        {
            StopPreview();
            stream = Clips.Preview(data);
            player = new SoundPlayer(stream);
            player.Load();
            player.Play();
            playing = control;
            if (playing != null) playing.Content = "Stop";
            playTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(data.Length / 88200.0 + .1) };
            playTimer.Tick += delegate { StopPreview(); };
            playTimer.Start();
        }

        void Home()
        {
            StopPreview();
            Panel("Home").Visibility = Visibility.Visible;
            Panel("Editor").Visibility = Visibility.Collapsed;
            Panel("Editor").Children.Clear();
            original = null;
            editing = null;
            Find<ScrollViewer>("Scroll").ScrollToTop();
            Render();
        }

        internal void Edit(Clip clip)
        {
            StopPreview();
            editing = clip;
            Panel("Home").Visibility = Visibility.Collapsed;
            Box("Notice").Visibility = Visibility.Collapsed;
            var root = Panel("Editor");
            root.Children.Clear();
            root.Visibility = Visibility.Visible;
            Find<ScrollViewer>("Scroll").ScrollToTop();
            var header = new DockPanel { Margin = new Thickness(0,2,0,14) };
            var back = Button("‹   All clips",Home,"Quiet");
            DockPanel.SetDock(back,Dock.Left);
            header.Children.Add(back);
            var folder = Button("Show files", () => Browse(clip.Folder),"Quiet");
            DockPanel.SetDock(folder,Dock.Right);
            header.Children.Add(folder);
            var title = Text("Soundboard editor");
            title.Style = Style("Heading");
            title.HorizontalAlignment = HorizontalAlignment.Center;
            header.Children.Add(title);
            root.Children.Add(header);
            var tracks = new WrapPanel { Margin = new Thickness(0,0,0,9) };
            root.Children.Add(tracks);
            foreach (var path in clip.Tracks)
            {
                var b = Button(Clip.FileName(path).Replace("App - ",""), () => SelectTrack(path,tracks));
                b.MaxWidth = 360;
                b.Tag = path;
                b.ToolTip = Clip.FileName(path);
                b.Margin = new Thickness(0,0,8,8);
                tracks.Children.Add(b);
            }
            var panel = new StackPanel();
            root.Children.Add(new Border { Style = Style("Panel"), Padding = new Thickness(22), Child = panel });
            range = Text("");
            range.FontWeight = FontWeights.SemiBold;
            range.Foreground = Color("Accent");
            panel.Children.Add(range);
            selection = new Wave { Height = 136, Margin = new Thickness(0,20,0,15), Edited = UpdateRange };
            panel.Children.Add(selection);
            var hint = Text("Drag the selection to move it. Drag either edge to trim.", true);
            panel.Children.Add(hint);
            var controls = new DockPanel { Margin = new Thickness(0,18,0,20) };
            var name = Text("Length");
            name.Margin = new Thickness(0,0,16,0);
            controls.Children.Add(name);
            length = new Slider { Minimum=.1, Maximum=4.9, SmallChange=.05, LargeChange=.5, VerticalAlignment=VerticalAlignment.Center };
            length.ValueChanged += delegate
            {
                if (original == null || updating) return;
                int count = Math.Min((int)Math.Round(length.Value * History.Rate), original.Length / 2);
                selection.Start = Math.Min(selection.Start, original.Length / 2 - count);
                selection.End = selection.Start + count;
                selection.InvalidateVisual();
                UpdateRange();
            };
            var later = Button("+ 0.1s",()=>Shift(4410));
            var earlier = Button("− 0.1s",()=>Shift(-4410));
            later.Margin = earlier.Margin = new Thickness(8,0,0,0);
            DockPanel.SetDock(later,Dock.Right); DockPanel.SetDock(earlier,Dock.Right);
            controls.Children.Add(later); controls.Children.Add(earlier);
            controls.Children.Add(length);
            panel.Children.Add(controls);
            var actions = new DockPanel { LastChildFill = true };
            preview = Button("Preview",delegate
            {
                if (playing == preview) { StopPreview(); return; }
                try { Play(Clips.Selection(original,selection.Start,selection.End-selection.Start),preview); }
                catch (Exception e) { Toast(e.Message); }
            });
            preview.Width = 155;
            preview.Margin = new Thickness(0,0,14,0);
            export = Button("Export Soundboard MP3",Export,"Primary");
            export.Height = 44;
            actions.Children.Add(preview);
            actions.Children.Add(export);
            panel.Children.Add(actions);
            var help = Text("Exports a new MP3 up to 4.9 seconds long and selects it in File Explorer. The full WAV stays in Tracks.",true);
            help.TextWrapping = TextWrapping.Wrap;
            help.Margin = new Thickness(2,15,8,0);
            root.Children.Add(help);
            SelectTrack(clip.Tracks[0],tracks);
        }

        bool updating;

        void SelectTrack(string path, WrapPanel buttons)
        {
            StopPreview();
            try
            {
                var data = Clips.ReadWave(path);
                source = path;
                original = data;
                foreach (Button b in buttons.Children)
                {
                    b.Foreground = (string)b.Tag == path ? Color("Accent") : Color("Muted");
                    b.BorderBrush = (string)b.Tag == path ? Color("Accent") : Color("Rule");
                }
                selection.Load(data);
                UpdateRange();
            }
            catch (Exception e) { Toast(e.Message); Home(); Reload(); }
        }

        void Shift(int frames)
        {
            int distance = Math.Max(-selection.Start,Math.Min(original.Length / 2 - selection.End,frames));
            selection.Start += distance;
            selection.End += distance;
            selection.InvalidateVisual();
            UpdateRange();
        }

        void UpdateRange()
        {
            StopPreview();
            updating = true;
            double duration = (selection.End - selection.Start) / 44100.0;
            length.Maximum = Math.Min(4.9, original.Length / 88200.0);
            length.Value = duration;
            range.Text = String.Format("{0:0.00}s – {1:0.00}s    /    {2:0.00}s total                  Selection   {3:0.00}s",
                selection.Start / 44100.0, selection.End / 44100.0, original.Length / 88200.0, duration);
            updating = false;
        }

        async void Export()
        {
            StopPreview();
            var button = export;
            button.IsEnabled = false;
            var data = original;
            int start = selection.Start, count = selection.End - start;
            string file = Path.Combine(editing.Folder, Clip.FileName(source) + " - cut " + DateTime.Now.ToString("HH-mm-ss-fff") + ".mp3");
            work++;
            try
            {
                await Task.Run(() => Clips.Export(file,data,start,count));
                Toast("New Soundboard MP3 saved.");
                if (!offline && !quitAfterWrite) Browse(file);
            }
            catch (Exception e) { Toast(e.Message); }
            finally { button.IsEnabled = true; Finished(); }
        }
    }
}
