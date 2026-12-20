using System;
using System.IO;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        sealed class Lane
        {
            internal string File, Title;
            internal Button Label;
            internal Border Row;
            internal TextBlock Mark;
            internal Wave Wave;
            internal TrackOverview Source;
        }

        SoundPlayer player;
        MemoryStream stream;
        DispatcherTimer playTimer;
        Button playing;
        string currentPreview;
        Clip editing;
        Lane[] lanes;
        Lane selected;
        int frames;
        const int DetailFrames = History.Rate * 12;
        Wave detail;
        TextBlock detailTime;
        int detailStart;
        TextBlock range, duration, rulerMid, rulerEnd, exportName;
        Button preview, export;
        Slider length;
        bool updating;
        CancellationTokenSource pendingRead;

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

        void ClearEditor()
        {
            StopPreview();
            if (pendingRead != null) { pendingRead.Cancel(); pendingRead = null; }
            if (lanes != null)
                foreach (var lane in lanes)
                    if (lane != null) lane.Source = null;
            selected = null;
            lanes = null;
            detail = null;
            detailTime = null;
            editing = null;
            frames = 0;
            var root = Panel("Editor");
            root.Children.Clear();
            NameScope.SetNameScope(root, new NameScope());
            Find<ScrollViewer>("Scroll").ScrollToTop();
        }

        void Home()
        {
            ClearEditor();
            Panel("Home").Visibility = Visibility.Visible;
            Panel("Editor").Visibility = Visibility.Collapsed;
            Render();
        }

        internal void Edit(Clip clip)
        {
            ClearEditor();
            editing = clip;
            Panel("Home").Visibility = Visibility.Collapsed;
            Box("Notice").Visibility = Visibility.Collapsed;
            var root = Panel("Editor");
            root.Visibility = Visibility.Visible;
            var header = new DockPanel { Margin = new Thickness(0,2,0,14) };
            var back = Button("‹   All clips",Home,"Quiet");
            DockPanel.SetDock(back,Dock.Left);
            header.Children.Add(back);
            var folder = Button(clip.Imported ? "Show file" : "Show files",
                () => Browse(clip.Imported ? clip.Tracks[0] : clip.Folder),"Quiet");
            DockPanel.SetDock(folder,Dock.Right);
            header.Children.Add(folder);
            var title = Text("Soundboard editor");
            title.Style = Style("Heading");
            title.HorizontalAlignment = HorizontalAlignment.Center;
            header.Children.Add(title);
            root.Children.Add(header);
            if (clip.Imported)
            {
                var filename = Text(Path.GetFileName(clip.Tracks[0]));
                filename.ToolTip = clip.Tracks[0];
                filename.Foreground = Color("Accent");
                filename.Margin = new Thickness(2,0,2,10);
                root.Children.Add(filename);
            }

            lanes = new Lane[clip.Tracks.Length];
            var panel = new StackPanel();
            root.Children.Add(new Border { Style = Style("Panel"), Padding = new Thickness(14,15,14,13), Child = panel });
            var heading = new DockPanel { Margin = new Thickness(10,0,lanes.Length > 5 ? 22 : 10,10) };
            var trackLabel = Text(lanes.Length == 1 ? "1 track" : lanes.Length + " tracks");
            trackLabel.Width = 146;
            trackLabel.FontWeight = FontWeights.SemiBold;
            heading.Children.Add(trackLabel);
            var ruler = new Grid();
            ruler.Children.Add(Text("0s",true));
            rulerMid = Text("",true);
            rulerMid.HorizontalAlignment = HorizontalAlignment.Center;
            ruler.Children.Add(rulerMid);
            rulerEnd = Text("",true);
            rulerEnd.HorizontalAlignment = HorizontalAlignment.Right;
            ruler.Children.Add(rulerEnd);
            heading.Children.Add(ruler);
            panel.Children.Add(heading);

            var rows = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 275, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
            int apps = 0;
            for (int i = 0; i < lanes.Length; i++)
            {
                var file = clip.Tracks[i];
                var name = Clip.FileName(file);
                bool app = !clip.Imported && name.StartsWith("App - ",StringComparison.Ordinal);
                var lane = new Lane { File = file, Title = clip.Imported ? "Audio" : app ? name.Substring(6) : name };
                lanes[i] = lane;
                Brush tint = clip.Imported || name == "Full mix" ? Color("Accent") : name == "PC audio" ? Brushes.LightSkyBlue :
                    name == "Microphone" ? Brushes.LightPink : AppColor(apps++);
                string icon = clip.Imported || name == "Full mix" ? "\uE8D6" : name == "PC audio" ? "\uE767" :
                    name == "Microphone" ? "\uE720" : "\uECAA";
                var btn = lane.Label = Button("", () => SelectLane(lane), "Quiet");
                root.RegisterName("Track"+i,btn);
                btn.ToolTip = "Select " + name + " for preview and export";
                btn.Width = 146;
                btn.IsEnabled = false;
                btn.Padding = new Thickness(4,0,5,0);
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetName(btn, "Select " + name);
                var caption = new DockPanel();
                var glyph = Text(icon);
                glyph.Style = Style("Symbol");
                glyph.Foreground = tint;
                glyph.FontSize = 15;
                caption.Children.Add(glyph);
                var mark = lane.Mark = Text("");
                mark.FontFamily = new FontFamily("Segoe MDL2 Assets");
                mark.FontSize = 12;
                mark.Width = 15;
                mark.Foreground = tint;
                DockPanel.SetDock(mark,Dock.Right);
                caption.Children.Add(mark);
                var label = Text(lane.Title);
                label.FontSize = 13;
                caption.Children.Add(label);
                btn.Content = caption;
                var wave = lane.Wave = new Wave {
                    Tint = tint, Chosen = delegate { btn.Focus(); SelectLane(lane); },
                    Edited = delegate { SetRange(lane.Wave.Start, lane.Wave.End); },
                    Margin = new Thickness(0,3,0,3)
                };
                root.RegisterName("Wave"+i,wave);
                var line = new DockPanel();
                line.Children.Add(btn);
                line.Children.Add(wave);
                var row = lane.Row = new Border {
                    Height = clip.Imported ? 148 : lanes.Length < 3 ? 87 : lanes.Length < 5 ? 63 : 51,
                    Margin = new Thickness(0,2,0,2), Padding = new Thickness(8,1,8,1),
                    CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                    Child = line
                };
                rows.Children.Add(row);
                btn.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { TrackKey(lane,e); };
            }
            if (clip.Imported)
            {
                detailStart = -1;
                detailTime = Text("",true);
                detailTime.Visibility = Visibility.Collapsed;
                detailTime.Margin = new Thickness(9,11,0,2);
                detailTime.Foreground = Color("Accent");
                panel.Children.Add(detailTime);
                detail = new Wave { Height = 100, Margin = new Thickness(9,5,9,0),
                    Visibility = Visibility.Collapsed, Chosen = () => lanes[0].Label.Focus(),
                    Edited = () => SetRange(detailStart + detail.Start,detailStart + detail.End) };
                root.RegisterName("Detail",detail);
                panel.Children.Add(detail);
            }
            var hint = Text(clip.Imported ? "Click to move the selection. Drag either edge to trim." :
                "Choose a track. Drag the highlight to move it or drag either edge to trim.",true);
            hint.Margin = new Thickness(9,10,0,0);
            panel.Children.Add(hint);

            BuildTools(root);
            LoadTracks();
        }

        Brush AppColor(int index)
        {
            switch (index % 5)
            {
                case 0: return Color("Mint");
                case 1: return Brushes.SandyBrown;
                case 2: return Brushes.Plum;
                case 3: return Brushes.Khaki;
                default: return Brushes.PaleTurquoise;
            }
        }

        void BuildTools(StackPanel root)
        {
            var panel = new StackPanel();
            root.Children.Add(new Border { Style = Style("Panel"), Padding = new Thickness(19,16,19,18),
                Margin = new Thickness(0,13,0,0), Child = panel });
            var top = new Grid();
            range = Text("Reading tracks…");
            range.FontWeight = FontWeights.SemiBold;
            duration = Text("");
            duration.HorizontalAlignment = HorizontalAlignment.Right;
            duration.Foreground = Color("Accent");
            duration.FontWeight = FontWeights.SemiBold;
            top.Children.Add(range);
            top.Children.Add(duration);
            panel.Children.Add(top);

            var controls = new DockPanel { Margin = new Thickness(0,12,0,16) };
            var name = Text("Length",true);
            name.Margin = new Thickness(0,0,13,0);
            controls.Children.Add(name);
            length = new Slider { IsEnabled = false, Minimum=.1, Maximum=4.9, SmallChange=.05, LargeChange=.5,
                Margin = new Thickness(0,0,6,0), VerticalAlignment=VerticalAlignment.Center };
            root.RegisterName("Duration",length);
            AutomationProperties.SetName(length,"Selection length in seconds");
            length.ValueChanged += delegate
            {
                if (selected == null || updating) return;
                int count = Math.Min((int)Math.Round(length.Value * History.Rate),frames);
                int start = Math.Min(selected.Wave.Start,frames-count);
                SetRange(start,start+count);
            };
            var later = Button("+ 0.1s",()=>Shift(4410));
            var earlier = Button("− 0.1s",()=>Shift(-4410));
            later.ToolTip = "Move selection later";
            earlier.ToolTip = "Move selection earlier";
            later.Margin = earlier.Margin = new Thickness(8,0,0,0);
            DockPanel.SetDock(later,Dock.Right); DockPanel.SetDock(earlier,Dock.Right);
            controls.Children.Add(later); controls.Children.Add(earlier);
            controls.Children.Add(length);
            panel.Children.Add(controls);
            var actions = new DockPanel();
            preview = Button("Preview",PreviewSelection);
            preview.Width = 155;
            preview.Margin = new Thickness(0,0,14,0);
            export = Button("",Export,"Primary");
            root.RegisterName("Export",export);
            export.Height = 44;
            exportName = Text("Export MP3");
            exportName.MaxWidth = 350;
            export.Content = exportName;
            preview.IsEnabled = export.IsEnabled = false;
            actions.Children.Add(preview);
            actions.Children.Add(export);
            panel.Children.Add(actions);
            var help = Text(editing.Imported ?
                "Export up to 4.9 seconds to the Exports folder inside your clips folder. The original file stays unchanged." :
                "The MP3 includes only the selected track, up to 4.9 seconds. Original WAVs stay in Tracks.",true);
            help.TextWrapping = TextWrapping.Wrap;
            help.Margin = new Thickness(2,12,6,0);
            root.Children.Add(help);
        }

        async void LoadTracks()
        {
            var cancel = pendingRead = new CancellationTokenSource();
            var tracks = lanes;
            bool imported = editing.Imported;
            try
            {
                foreach (var lane in tracks)
                {
                    if (closing || cancel.IsCancellationRequested) return;
                    try
                    {
                        var overview = await Task.Run(() => new TrackOverview(lane.File,cancel.Token,imported),cancel.Token);
                        if (closing || cancel.IsCancellationRequested) return;
                        if (frames != 0 && overview.Frames != frames)
                            throw new InvalidDataException("Track length differs from the other channels.");
                        frames = overview.Frames;
                        lane.Source = overview;
                        lane.Wave.Load(overview);
                        lane.Label.IsEnabled = true;
                        if (selected == null)
                        {
                            rulerMid.Text = (frames/88200.0).ToString("0.##") + "s";
                            rulerEnd.Text = (frames/44100.0).ToString("0.##") + "s";
                            length.IsEnabled = preview.IsEnabled = export.IsEnabled = true;
                            SelectLane(lane);
                            SetRange(lane.Wave.Start,lane.Wave.End);
                        }
                        else
                        {
                            lane.Wave.Start = selected.Wave.Start;
                            lane.Wave.End = selected.Wave.End;
                            Highlight(lane);
                        }
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception e)
                    {
                        if (closing || cancel.IsCancellationRequested) return;
                        lane.Mark.Text = "\uE7BA";
                        lane.Row.ToolTip = e.Message;
                        Toast(lane.Title + " is unavailable. " + e.Message);
                    }
                }
                if (selected == null) range.Text = imported ? "Could not open this file. Try another clip." :
                    "No readable tracks. Check the original WAV files.";
            }
            finally
            {
                if (pendingRead == cancel) pendingRead = null;
                cancel.Dispose();
            }
        }

        void Highlight(Lane lane)
        {
            bool on = lane == selected;
            lane.Wave.IsSelected = on;
            lane.Row.Background = on ? Color("Rule") : Window.Background;
            lane.Row.BorderBrush = on ? lane.Wave.Tint : Brushes.Transparent;
            lane.Mark.Text = on ? "\uE73E" : "";
            lane.Label.Foreground = on ? Color("Ink") : Color("Muted");
            lane.Wave.InvalidateVisual();
        }

        void SelectLane(Lane lane)
        {
            if (selected == lane || !lane.Wave.HasPeaks) return;
            StopPreview();
            var previous = selected;
            selected = lane;
            if (previous != null) Highlight(previous);
            Highlight(selected);
            exportName.Text = editing.Imported ? "Export Soundboard MP3" : "Export " + lane.Title + " MP3";
            export.ToolTip = exportName.Text;
            preview.ToolTip = "Preview " + lane.Title;
            AutomationProperties.SetName(export, exportName.Text);
            AutomationProperties.SetName(preview, "Preview " + lane.Title);
        }

        void TrackKey(Lane lane, KeyEventArgs e)
        {
            if (!lane.Wave.HasPeaks) return;
            int step = Keyboard.Modifiers == ModifierKeys.Shift ? 441 : 4410;
            if (e.Key == Key.Left || e.Key == Key.Right)
            {
                SelectLane(lane);
                Shift(e.Key == Key.Left ? -step : step);
            }
            else if (e.Key == Key.Up || e.Key == Key.Down)
            {
                int d = e.Key == Key.Up ? -1 : 1;
                for (int i = Array.IndexOf(lanes,lane)+d; i >= 0 && i < lanes.Length; i += d)
                {
                    if (!lanes[i].Wave.HasPeaks) continue;
                    lanes[i].Label.Focus();
                    SelectLane(lanes[i]);
                    break;
                }
            }
            else if (e.Key == Key.Space)
            {
                SelectLane(lane);
                if (!e.IsRepeat) PreviewSelection();
            }
            else return;
            e.Handled = true;
        }

        void Shift(int amount)
        {
            if (selected == null) return;
            var wave = selected.Wave;
            int distance = Math.Max(-wave.Start,Math.Min(frames-wave.End,amount));
            SetRange(wave.Start+distance,wave.End+distance);
        }

        void SetRange(int start, int end)
        {
            StopPreview();
            foreach (var lane in lanes)
            {
                if (!lane.Wave.HasPeaks) continue;
                lane.Wave.Start = start;
                lane.Wave.End = end;
                lane.Wave.InvalidateVisual();
            }
            if (detail != null && frames > 30 * History.Rate)
            {
                if (detailStart < 0 || start < detailStart || end > detailStart + DetailFrames)
                {
                    selected.Row.Height = 90;
                    detailStart = Math.Max(0, Math.Min(frames - DetailFrames, (start + end - DetailFrames) / 2));
                    detail.Detail(selected.Source,detailStart,DetailFrames);
                    detailTime.Text = String.Format("Fine trim   ·   {0:0.00}s – {1:0.00}s",
                        detailStart/44100.0, (detailStart + DetailFrames)/44100.0);
                    detailTime.Visibility = detail.Visibility = Visibility.Visible;
                }
                detail.Start = start - detailStart;
                detail.End = end - detailStart;
                detail.InvalidateVisual();
            }
            updating = true;
            length.Minimum = Math.Min(.1,frames/44100.0);
            length.Maximum = Math.Min(4.9,frames/44100.0);
            length.Value = (end-start)/44100.0;
            range.Text = String.Format("Selection   {0:0.00}s  –  {1:0.00}s",start/44100.0,end/44100.0);
            duration.Text = String.Format("{0:0.00}s  /  4.90s",length.Value);
            updating = false;
        }

        void PreviewSelection()
        {
            if (selected == null) return;
            if (playing == preview) { StopPreview(); return; }
            try
            {
                var wave = selected.Wave;
                var data = selected.Source.ReadCut(wave.Start,wave.End-wave.Start);
                Play(Clips.Selection(data,0,data.Length/2),preview);
            }
            catch (Exception e) { Toast(e.Message); }
        }

        async void Export()
        {
            if (selected == null || !export.IsEnabled) return;
            StopPreview();
            var button = export;
            button.IsEnabled = false;
            var source = selected.Source;
            int start = selected.Wave.Start, count = selected.Wave.End - start;
            work++;
            try
            {
                bool imported = editing.Imported;
                string directory = imported ? Path.Combine(settings.Folder,"Exports") : editing.Folder;
                string name = Clip.FileName(selected.File);
                if (imported && name.Length > 64) name = name.Substring(0,Char.IsHighSurrogate(name[63]) ? 63 : 64);
                string stamp = DateTime.Now.ToString(imported ? "yyyy-MM-dd HH-mm-ss-fff" : "HH-mm-ss-fff");
                string file = Path.Combine(directory, name + " - cut " + stamp + ".mp3");
                await Task.Run(() =>
                {
                    if (imported) Directory.CreateDirectory(directory);
                    Clips.Export(file,source.ReadCut(start,count),0,count);
                });
                Toast("New Soundboard MP3 saved.");
                if (!offline && !quitAfterWrite) Browse(file);
            }
            catch (Exception e) { Toast(e.Message); }
            finally { button.IsEnabled = true; Finished(); }
        }
    }
}
