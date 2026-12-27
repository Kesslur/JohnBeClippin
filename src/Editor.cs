using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        sealed class Lane
        {
            internal string File, Title;
            internal Button Label, Solo;
            internal bool Included, Pc, App, Mic, Combined, Added;
            internal Border Check;
            internal Border Row;
            internal Brush SelectedBackground;
            internal TextBlock Mark;
            internal Wave Wave;
            internal TrackOverview Source;
            internal readonly ClipGain Gain = new ClipGain();
            internal Slider Fader;
            internal Button Level;
        }

        ScrollViewer trackList;
        TextBlock trackLabel;
        Button playFull;
        Clip editing;
        Lane[] lanes;
        Lane selected;
        int frames;
        const int DetailFrames = History.Rate * 12;
        Wave detail;
        TextBlock detailTime;
        int detailStart;
        TextBlock lengthLimit, discordWarning;
        TextBlock range, duration, rulerStart, rulerQuarter, rulerMid, rulerThreeQuarters, rulerEnd, exportName;
        Button preview, export, discordLength;
        Slider length;
        int selectionFrames, initialStart, discordStart;
        bool updating, exporting;
        CancellationTokenSource pendingRead;

        void ClearEditor(bool resetHistory = true)
        {
            StopPreview();
            if (resetHistory) ResetEdits();
            if (addRead != null) { addRead.Cancel(); addRead = null; }
            cutOut = keepOnly = undoEdit = redoEdit = addAudio = null;
            replaceAudio = layerAudio = null;
            if (pendingRead != null) { pendingRead.Cancel(); pendingRead = null; }
            if (lanes != null)
                foreach (var lane in lanes)
                    if (lane != null)
                    {
                        if (lane.Wave != null) lane.Wave.ReleaseTrack();
                        lane.Source = null;
                    }
            if (detail != null) detail.ReleaseTrack();
            clipGain = null;
            timeline = fineView = null;
            selectionFrames = 0;
            selected = null;
            trackList = null;
            lanes = null;
            detail = null;
            detailTime = null;
            editing = null;
            previousClip = nextClip = null;
            editorLibrary = null;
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

        internal void Edit(Clip clip, ClipLibrary library = null)
        {
            ResetEdits();
            BuildEditor(clip,library,null);
        }

        void BuildEditor(Clip clip, ClipLibrary library, EditState restore)
        {
            ClearEditor(false);
            editing = clip;
            exporting = false;
            // Full mix is a library convenience. Prefer independent originals
            // unless someone explicitly opened the pre-mixed file.
            var files = clip.Tracks;
            if (!clip.Imported)
            {
                var names = files.Select(Clip.FileName).ToArray();
                bool separate = names.Contains("PC audio") && names.Contains("Microphone");
                files = files.Where(f => !separate || Clip.FileName(f) != "Full mix" ||
                    String.Equals(f,clip.Requested,StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => String.Equals(f,clip.Requested,StringComparison.OrdinalIgnoreCase) ? 0 :
                        Clip.FileName(f) == "Full mix" ? 1 : Clip.FileName(f) == "PC audio" ? 2 :
                        Clip.FileName(f) == "Microphone" ? 3 : 4).ToArray();
            }
            Panel("Home").Visibility = Visibility.Collapsed;
            Box("Notice").Visibility = Visibility.Collapsed;
            var root = Panel("Editor");
            root.Visibility = Visibility.Visible;
            var header = new Grid { Margin = new Thickness(0,2,0,14) };
            bool adding = destination != null;
            var back = adding ? Button("‹   Cancel",CancelAdd,"Quiet") : Button("‹   All clips",Home,"Quiet");
            root.RegisterName(adding ? "CancelAdd" : "EditorBack",back);
            back.Padding = new Thickness(4,4,5,4);
            var navigation = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            navigation.Children.Add(back);
            header.Children.Add(navigation);
            var headingText = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, MaxWidth = 186 };
            var title = Text(adding ? "Add audio" : "Soundboard editor");
            title.Style = Style("Heading");
            title.HorizontalAlignment = HorizontalAlignment.Center;
            headingText.Children.Add(title);
            header.Children.Add(headingText);
            bool oneFile = clip.Imported && clip.Tracks.Length == 1;
            var folder = Button(oneFile ? "Show file" : "Show files",
                () => Browse(oneFile ? clip.Tracks[0] : clip.Folder),"Quiet");
            var actions = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(folder);
            if (adding) editorLibrary = library;
            else if (clip.InLibrary(settings.Folder)) BuildNavigation(root,navigation,headingText,library);
            if (!adding && ClipRemoval.CanOffer(clip,settings.Folder))
            {
                var remove = Button("Delete", () => AskDelete(clip),"Quiet");
                root.RegisterName("EditorDelete",remove);
                remove.ToolTip = "Move this recording and its exports to the Recycle Bin";
                AutomationProperties.SetName(remove,"Delete clip");
                AutomationProperties.SetAutomationId(remove,"EditorDelete");
                var caption = new StackPanel { Orientation = Orientation.Horizontal };
                caption.Children.Add(new System.Windows.Shapes.Path { Style = Style("TrashMark"),
                    Margin = new Thickness(0,0,7,0) });
                caption.Children.Add(new TextBlock { Text = "Delete", Foreground = Brushes.LightPink,
                    VerticalAlignment = VerticalAlignment.Center });
                remove.Content = caption;
                actions.Children.Add(remove);
            }
            header.Children.Add(actions);
            root.Children.Add(header);
            if (clip.Imported)
            {
                var filename = Text(files.Length == 1 ? Path.GetFileName(files[0]) :
                    "Synchronized files   ·   All tracks start at 0s");
                filename.ToolTip = String.Join(Environment.NewLine,files);
                filename.Foreground = Color("Accent");
                filename.Margin = new Thickness(2,0,2,10);
                root.Children.Add(filename);
            }

            if (adding) AddInstructions(root);
            int originalTracks = files.Length;
            lanes = new Lane[originalTracks + (restore == null ? 0 : restore.AddedNames.Length)];
            var panel = new StackPanel();
            root.Children.Add(new Border { Style = Style("Panel"), Padding = new Thickness(12,13,12,10), Child = panel });
            var heading = new DockPanel { Margin = new Thickness(9,0,9,10) };
            trackLabel = Text(lanes.Length == 1 ? "1 track" : lanes.Length + " tracks");
            root.RegisterName("PlaybackTime",trackLabel);
            trackLabel.Width = 177;
            trackLabel.Height = 20;
            trackLabel.FontWeight = FontWeights.SemiBold;
            heading.Children.Add(trackLabel);
            var ruler = new Grid();
            var quarters = new Grid { Visibility = Visibility.Collapsed };
            quarters.ColumnDefinitions.Add(new ColumnDefinition());
            quarters.ColumnDefinitions.Add(new ColumnDefinition());
            rulerQuarter = Text("",true);
            rulerThreeQuarters = Text("",true);
            rulerQuarter.HorizontalAlignment = rulerThreeQuarters.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(rulerThreeQuarters,1);
            quarters.Children.Add(rulerQuarter);
            quarters.Children.Add(rulerThreeQuarters);
            ruler.Children.Add(quarters);
            ruler.SizeChanged += delegate { quarters.Visibility = Show(ruler.ActualWidth >= 640); };
            rulerStart = Text("0s",true);
            ruler.Children.Add(rulerStart);
            rulerMid = Text("",true);
            rulerMid.HorizontalAlignment = HorizontalAlignment.Center;
            ruler.Children.Add(rulerMid);
            rulerEnd = Text("",true);
            rulerEnd.HorizontalAlignment = HorizontalAlignment.Right;
            ruler.Children.Add(rulerEnd);
            heading.Children.Add(ruler);
            panel.Children.Add(heading);

            var rows = new StackPanel();
            trackList = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            trackList.ScrollChanged += delegate(object sender, ScrollChangedEventArgs e)
            {
                var list = (ScrollViewer)sender;
                double scrollbar = Math.Max(0,list.ActualWidth-list.ViewportWidth);
                heading.Margin = new Thickness(9,0,9+scrollbar,10);
            };
            panel.Children.Add(trackList);
            int apps = 0;
            for (int i = 0; i < lanes.Length; i++)
            {
                bool added = i >= originalTracks;
                string file = added ? restore.AddedNames[i-originalTracks] : files[i];
                string name = added ? file : Clip.FileName(file);
                bool native = !added && !clip.Imported;
                bool app = native && name.StartsWith("App - ",StringComparison.Ordinal);
                var lane = new Lane { File = file, Added = added, App = app, Mic = native && name == "Microphone",
                    Pc = native && name == "PC audio", Combined = native && name == "Full mix" };
                lane.Title = added ? file : lane.Mic ? "You · Mic" : app ? name.Substring(6) :
                    clip.Imported && lanes.Length == 1 ? "Audio" : name;
                lanes[i] = lane;
                Brush tint = lane.Pc ? Color("Blue") : lane.Mic ? Color("Rose") :
                    lane.Combined || (clip.Imported && i == 0) ? Color("Accent") : AppColor(apps++);
                var wash = tint.Clone();
                wash.Opacity = .095;
                wash.Freeze();
                lane.SelectedBackground = wash;
                var btn = lane.Label = Button("", () => ToggleLane(lane,false), "Quiet");
                root.RegisterName("Track"+i,btn);
                btn.ToolTip = "Include or mute " + name;
                btn.Width = 126;
                btn.IsEnabled = false;
                btn.Padding = new Thickness(4,0,4,0);
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetName(btn, "Include " + lane.Title);
                var caption = new DockPanel();
                var mark = lane.Mark = Text("");
                mark.FontFamily = new FontFamily("Segoe MDL2 Assets");
                mark.FontSize = 11;
                mark.FontWeight = FontWeights.Bold;
                mark.Foreground = Window.Background;
                mark.HorizontalAlignment = HorizontalAlignment.Center;
                var check = lane.Check = new Border { Width=17, Height=17, Child=mark,
                    BorderBrush=tint, BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(4),
                    VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,9,0) };
                caption.Children.Add(check);
                var label = Text(lane.Title);
                label.FontSize = 13;
                caption.Children.Add(label);
                btn.Content = caption;
                var solo = lane.Solo = Button("Solo", () => ToggleLane(lane,true), "Quiet");
                root.RegisterName("Solo"+i,solo);
                solo.ToolTip = "Listen to and export only " + lane.Title;
                AutomationProperties.SetName(solo, "Solo " + lane.Title);
                solo.Width = 43;
                solo.FontSize = 12;
                solo.MinHeight = 27;
                solo.Height = 27;
                solo.Margin = new Thickness(0,0,8,0);
                solo.Padding = new Thickness(2,0,2,0);
                solo.IsEnabled = false;
                solo.BorderBrush = Color("Rule");
                solo.Visibility = Show(lanes.Length > 1);
                if (lanes.Length == 1) btn.Width = 177;
                var wave = lane.Wave = new Wave {
                    Tint = tint, Scrolled = ScrollTimeline, Chosen = delegate { btn.Focus(); FocusLane(lane); },
                    Edited = delegate { SetRange(lane.Wave.Start, lane.Wave.End); },
                    Margin = new Thickness(0,3,0,3)
                };
                root.RegisterName("Wave"+i,wave);
                var line = new DockPanel();
                if (lanes.Length == 1) line.Children.Add(btn);
                else line.Children.Add(TrackControls(root,lane,i));
                line.Children.Add(wave);
                var row = lane.Row = new Border {
                    Margin = new Thickness(0,2,0,2), Padding = new Thickness(8,1,8,1),
                    CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                    Child = line
                };
                root.RegisterName("TrackRow"+i,row);
                rows.Children.Add(row);
                btn.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { TrackKey(lane,e); };
            }
            detailStart = -1;
            SizeTracks();
            detailTime = Text("",true);
            detailTime.Visibility = Visibility.Collapsed;
            detailTime.Margin = new Thickness(9,11,0,2);
            detailTime.Foreground = Color("Accent");
            panel.Children.Add(detailTime);
            detail = new Wave { Height = lanes.Length > 2 ? 72 : 100, Margin = new Thickness(9,5,9,0),
                Visibility = Visibility.Collapsed, Chosen = () => selected.Label.Focus(),
                Scrolled = ScrollTimeline,
                Edited = () => SetRange(detailStart + detail.Start,detailStart + detail.End,true) };
            root.RegisterName("Detail",detail);
            panel.Children.Add(detail);
            BuildZoomTools(panel);

            BuildTools(root);
            if (restore == null) LoadTracks();
            else RestoreEdit(restore);
        }

        // Use extra height for larger waveforms or to show more than four
        // tracks at once. Keep the existing compact sizes on short windows.
        void SizeTracks()
        {
            if (trackList == null) return;
            var area = Find<ScrollViewer>("Scroll");
            double extra = Math.Max(0, area.ActualHeight - (area.ActualWidth >= 1040 ? 664 : 754));
            trackList.MaxHeight = 275 + extra;
            if (lanes.Length > 4) return;
            double height = lanes.Length == 1 && detailStart >= 0 ? 90 :
                lanes.Length == 1 && editing.Imported ? 148 : lanes.Length < 3 ? 87 : 63;
            double bonus = Math.Min(lanes.Length < 3 ? 60 : 36, Math.Floor(extra/lanes.Length));
            foreach (var lane in lanes) lane.Row.Height = height + bonus;
        }

        Brush AppColor(int index)
        {
            switch (index % 5)
            {
                case 0: return Color("Mint");
                case 1: return Color("Amber");
                case 2: return Brushes.Plum;
                case 3: return Brushes.Khaki;
                default: return Brushes.PaleTurquoise;
            }
        }

        // At wider sizes keep the action buttons together alongside the
        // sliders. Reuse the same controls so focus and playback survive a resize.
        static Grid EditorTools(StackPanel settings, Button play, Button listen, FrameworkElement save)
        {
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.Children.Add(settings);
            var pair = new StackPanel { Orientation = Orientation.Horizontal };
            pair.Children.Add(play);
            pair.Children.Add(listen);
            var actions = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(pair);
            actions.Children.Add(save);
            layout.Children.Add(actions);
            Grid.SetRow(actions,1);
            actions.Margin = new Thickness(0,15,0,0);
            layout.SizeChanged += delegate
            {
                bool wide = layout.ActualWidth >= 940;
                if (wide == (Grid.GetColumn(actions) == 1)) return;
                Grid.SetColumn(actions,wide ? 1 : 0);
                Grid.SetRow(actions,wide ? 0 : 1);
                actions.Margin = wide ? new Thickness(30,0,0,0) : new Thickness(0,15,0,0);
                DockPanel.SetDock(pair,wide ? Dock.Top : Dock.Left);
                play.Width = wide ? 168 : 98;
                listen.Width = wide ? 168 : 110;
                listen.Margin = wide ? new Thickness(0) : new Thickness(0,0,12,0);
                pair.Margin = wide ? new Thickness(0,0,0,10) : new Thickness(0);
                actions.Width = wide ? 345 : Double.NaN;
            };
            return layout;
        }

        void BuildTools(StackPanel root)
        {
            var panel = new StackPanel();
            var tools = new Border { Style = Style("Panel"), Padding = new Thickness(18,15,18,16),
                Margin = new Thickness(0,12,0,0) };
            root.Children.Add(tools);
            var top = new DockPanel();
            discordLength = Button("Discord  4.9 s", SetDiscordLength);
            discordLength.IsEnabled = false;
            discordLength.Width = 137;
            discordLength.FontSize = 13;
            discordLength.Padding = new Thickness(3,4,3,4);
            discordLength.Margin = new Thickness(7,0,0,0);
            discordLength.Foreground = Color("Accent");
            discordLength.Background = Color("SoftAccent");
            discordLength.ToolTip = "Set the selection to 4.9 seconds for Discord Soundboard, or the whole clip if shorter";
            AutomationProperties.SetName(discordLength,"Set selection to 4.9 seconds for Discord");
            root.RegisterName("DiscordLength",discordLength);
            DockPanel.SetDock(discordLength,Dock.Right);
            top.Children.Add(discordLength);
            lengthLimit = Text("10 s max",true);
            lengthLimit.Width = 71;
            lengthLimit.TextAlignment = TextAlignment.Center;
            DockPanel.SetDock(lengthLimit,Dock.Right);
            top.Children.Add(lengthLimit);
            discordWarning = Text("⚠  Too long for Discord",true);
            discordWarning.Foreground = Color("Amber");
            discordWarning.Margin = new Thickness(8,0,6,0);
            discordWarning.Visibility = Visibility.Collapsed;
            discordWarning.ToolTip = "Choose Discord 4.9 s to shorten this cut, or export it at its current length.";
            AutomationProperties.SetLiveSetting(discordWarning,AutomationLiveSetting.Polite);
            root.RegisterName("DiscordWarning",discordWarning);
            DockPanel.SetDock(discordWarning,Dock.Right);
            top.Children.Add(discordWarning);
            range = Text("Reading tracks…");
            range.FontWeight = FontWeights.SemiBold;
            top.Children.Add(range);
            panel.Children.Add(top);

            var controls = new DockPanel { Margin = new Thickness(0,10,0,5) };
            var name = Text("Length",true);
            name.Width = 61;
            controls.Children.Add(name);
            length = new Slider { IsEnabled = false, Minimum=.1, Maximum=Clips.Limit / (double)History.Rate, SmallChange=.05, LargeChange=.5,
                IsMoveToPointEnabled=true, VerticalAlignment=VerticalAlignment.Center };
            length.ToolTip = "Set the selection length up to 10 seconds";
            root.RegisterName("Duration",length);
            AutomationProperties.SetName(length,"Selection length in seconds");
            length.ValueChanged += delegate
            {
                if (selected == null || updating) return;
                int count = Math.Min((int)Math.Round(length.Value * History.Rate),frames);
                int start = Math.Min(selected.Wave.Start,frames-count);
                SetRange(start,start+count,true);
            };
            var later = Button("0.1 s  ›",()=>Shift(4410));
            var earlier = Button("‹  0.1 s",()=>Shift(-4410));
            AutomationProperties.SetName(earlier,"Move selection earlier by 0.1 seconds");
            AutomationProperties.SetName(later,"Move selection later by 0.1 seconds");
            later.ToolTip = "Move selection later";
            earlier.ToolTip = "Move selection earlier";
            foreach (var button in new[] { earlier,later })
            {
                button.Width = 65;
                button.Padding = new Thickness(3,4,3,4);
                button.FontSize = 13;
                button.Margin = new Thickness(7,0,0,0);
            }
            DockPanel.SetDock(later,Dock.Right); DockPanel.SetDock(earlier,Dock.Right);
            controls.Children.Add(later); controls.Children.Add(earlier);
            duration = SliderReadout();
            controls.Children.Add(duration);
            controls.Children.Add(length);
            panel.Children.Add(controls);
            BuildVolume(root,panel);
            playFull = Button("Play", () => PlayEditor(false),"PlaybackButton");
            playFull.Width = 98;
            playFull.Margin = new Thickness(0,0,9,0);
            root.RegisterName("Play",playFull);
            preview = Button("Preview", () => PlayEditor(true),"PlaybackButton");
            preview.Width = 110;
            preview.Margin = new Thickness(0,0,12,0);
            root.RegisterName("Preview",preview);
            if (destination != null)
            {
                tools.Child = EditorTools(panel,playFull,preview,BuildInsertActions(root));
                playFull.IsEnabled = preview.IsEnabled = false;
                return;
            }
            export = Button("",Export,"Primary");
            root.RegisterName("Export",export);
            export.Height = 42;
            exportName = Text("Export MP3");
            exportName.MaxWidth = 291;
            var exportAction = new StackPanel { Orientation = Orientation.Horizontal };
            var exportIcon = Text("\uE896");
            exportIcon.Style = Style("Symbol");
            exportIcon.FontSize = 15;
            exportAction.Children.Add(exportIcon);
            exportAction.Children.Add(exportName);
            export.Content = exportAction;
            playFull.IsEnabled = preview.IsEnabled = export.IsEnabled = false;
            tools.Child = EditorTools(panel,playFull,preview,export);
            bool hasMic = lanes.Any(l => l.Mic || l.Combined);
            if (!editing.Imported && !hasMic && editing.MicNotice != null)
            {
                var notice = Text(editing.MicNotice,true);
                notice.Foreground = Wave.MarkerColor;
                notice.TextWrapping = TextWrapping.Wrap;
                notice.Margin = new Thickness(2,12,6,0);
                root.Children.Add(notice);
            }
            string help = editing.Imported ? "New MP3s go to Clips folder → Exports." :
                lanes.Any(l => l.Pc) && lanes.Any(l => l.App) ?
                "Choose PC audio for all apps, or select apps individually." : null;
            if (!editing.Imported && !hasMic && editing.MicNotice == null && settings.Mode > 0)
                help = "This recording has no microphone track.";
            if (undo.Count > 0)
                help = "Export the highlight before leaving. Your original files stay unchanged.";
            if (help != null)
            {
                var note = Text(help,true);
                note.TextWrapping = TextWrapping.Wrap;
                note.Margin = new Thickness(3,11,3,0);
                root.Children.Add(note);
            }
        }

        async void LoadTracks()
        {
            var cancel = pendingRead = new CancellationTokenSource();
            var tracks = lanes;
            bool imported = editing.Imported;
            int remaining = TrackOverview.ImportLimit;
            try
            {
                foreach (var lane in tracks)
                {
                    if (closing || cancel.IsCancellationRequested) return;
                    try
                    {
                        var overview = await Task.Run(() =>
                            new TrackOverview(lane.File,cancel.Token,imported,remaining),cancel.Token);
                        if (closing || cancel.IsCancellationRequested) return;
                        if (!imported && frames != 0 && overview.Frames != frames)
                            throw new InvalidDataException("Track length differs from the other channels.");
                        frames = Math.Max(frames,overview.Frames);
                        if (imported) remaining -= overview.Frames;
                        lane.Source = overview;
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception e)
                    {
                        if (closing || cancel.IsCancellationRequested) return;
                        lane.Mark.Foreground = Brushes.Orange;
                        lane.Mark.Text = "\uE7BA";
                        lane.Row.ToolTip = e.Message;
                        Toast(lane.Title + " is unavailable. " + e.Message);
                    }
                }
                // Publish the complete timeline together. A slow second read
                // must not change the mix after playback or export starts.
                selected = tracks.FirstOrDefault(l => l.Source != null);
                if (selected == null)
                {
                    range.Text = imported ? "Could not open the audio. Try another clip." :
                        "No readable tracks. Check the original WAV files.";
                    return;
                }
                foreach (var lane in tracks.Where(l => l.Source != null))
                {
                    lane.Wave.Load(lane.Source,frames);
                    lane.Label.IsEnabled = lane.Solo.IsEnabled = true;
                    lane.Included = imported || lane == selected ||
                        (editing.Requested == null && selected.Pc && lane.Mic);
                }
                var mix = Included();
                initialStart = mix.Max(l => l.Source.SuggestedStart);
                discordStart = mix.Max(l => l.Source.DiscordStart);
                SetTimeline(initialStart,Math.Min(frames,initialStart+Clips.Limit),null);
            }
            finally
            {
                if (pendingRead == cancel) pendingRead = null;
                cancel.Dispose();
            }
        }

        Lane[] Included()
        {
            return lanes.Where(l => l.Included).ToArray();
        }

        string TrackCount()
        {
            return lanes.Length == 1 ? (lanes[0].Included ? "1 track" : "Track muted") :
                Included().Length + " of " + lanes.Length + " selected";
        }

        void RefreshMix()
        {
            var mix = Included();
            foreach (var lane in lanes.Where(l => l.Source != null))
            {
                bool on = lane.Included;
                if (lane.Fader != null)
                {
                    lane.Fader.IsEnabled = true;
                    lane.Fader.Foreground = on ? lane.Wave.Tint : Color("Muted");
                    lane.Fader.Opacity = on ? 1 : .62;
                    lane.Level.IsEnabled = true;
                    lane.Level.Foreground = on ? lane.Wave.Tint : Color("Muted");
                }
                lane.Wave.IsSelected = on;
                lane.Row.Background = on ? lane.SelectedBackground : Color("Inset");
                lane.Check.Background = on ? lane.Wave.Tint : Brushes.Transparent;
                lane.Mark.Text = on ? "\uE73E" : "";
                lane.Label.Foreground = on ? Color("Ink") : Color("Muted");
                lane.Solo.Foreground = on && mix.Length == 1 ? lane.Wave.Tint : Color("Muted");
                lane.Solo.Background = on && mix.Length == 1 ? Color("Inset") : Brushes.Transparent;
                lane.Solo.BorderBrush = Brushes.Transparent;
                AutomationProperties.SetItemStatus(lane.Label,on ? "Included" : "Muted");
                lane.Wave.InvalidateVisual();
            }
            trackLabel.Text = TrackCount();
            editRevision++;
            gainSlider.IsEnabled = mix.Length > 0;
            autoGain.IsEnabled = mix.Length > 0 && !analyzing;
            playFull.IsEnabled = preview.IsEnabled = mix.Length > 0;
            export.IsEnabled = mix.Length > 0 && !exporting;
            string title = mix.Length == 1 ? mix[0].Title : "mix";
            string names = String.Join(", ",mix.Select(l => l.Title));
            if (destination == null)
            {
                exportName.Text = mix.Length == 0 ? "Select a track" : mix.Length > 1 ?
                    "Export mix MP3" : editing.Imported || mix[0].Added ? "Export MP3" : "Export " + title + " MP3";
                export.ToolTip = names.Length == 0 ? exportName.Text : "Export " + names;
                AutomationProperties.SetName(export,exportName.Text);
            }
            UpdateEditButtons();
            playFull.ToolTip = "Play " + names + " from start to finish";
            preview.ToolTip = "Preview the highlighted selection (up to 10 seconds)";
            AutomationProperties.SetName(playFull, "Play full " + title);
            AutomationProperties.SetName(preview, "Preview " + title);
        }

        void FocusLane(Lane lane)
        {
            if (selected == lane || lane.Source == null) return;
            selected = lane;
            if (detail != null && detail.HasPeaks)
            {
                detailStart = -1;
                SetRange(lane.Wave.Start,lane.Wave.End);
            }
        }

        void ToggleLane(Lane lane, bool solo)
        {
            if (lane.Source == null) return;
            StopPreview();
            bool include = solo || !lane.Included;
            // The PC loopback already contains the isolated applications.
            // Never double those signals or layer a pre-mixed master.
            if (include)
                foreach (var other in lanes)
                    if (solo || (!lane.Added && !other.Added && (lane.Combined || other.Combined ||
                        (lane.Pc && other.App) || (lane.App && other.Pc))))
                        other.Included = false;
            lane.Included = include;
            FocusLane(include ? lane : lanes.FirstOrDefault(l => l.Included) ?? lane);
            RefreshMix();
        }

        void TrackKey(Lane lane, KeyEventArgs e)
        {
            if (!lane.Wave.HasPeaks) return;
            int step = Keyboard.Modifiers == ModifierKeys.Shift ? 441 : 4410;
            if (e.Key == Key.Left || e.Key == Key.Right)
            {
                FocusLane(lane);
                Shift(e.Key == Key.Left ? -step : step);
            }
            else if (e.Key == Key.Up || e.Key == Key.Down)
            {
                int d = e.Key == Key.Up ? -1 : 1;
                for (int i = Array.IndexOf(lanes,lane)+d; i >= 0 && i < lanes.Length; i += d)
                {
                    if (!lanes[i].Wave.HasPeaks) continue;
                    lanes[i].Label.Focus();
                    FocusLane(lanes[i]);
                    break;
                }
            }
            else if (e.Key == Key.Enter)
            {
                if (!e.IsRepeat) ToggleLane(lane,false);
            }
            else if (e.Key == Key.Space)
            {
                FocusLane(lane);
                if (!e.IsRepeat)
                {
                    if (playback != null) StopPreview();
                    else PlayEditor(true);
                }
            }
            else return;
            e.Handled = true;
        }

        void SetDiscordLength()
        {
            if (selected == null) return;
            var wave = selected.Wave;
            int count = Math.Min(frames,Clips.DiscordLimit);
            int start = Math.Min(wave.Start,frames-count);
            if (!editing.Imported)
            {
                // For the original suggested cut, keep the last sound even if
                // there was a pause before the hotkey. Keep manual cuts in place.
                if (wave.Start == initialStart && wave.End-wave.Start == Math.Min(frames,Clips.Limit))
                    start = discordStart;
                else if (wave.End == frames)
                    start = frames-count;
            }
            if (start != wave.Start || start+count != wave.End)
                SetRange(start,start+count,true);
        }

        void Shift(int amount)
        {
            if (selected == null) return;
            var wave = selected.Wave;
            int distance = Math.Max(-wave.Start,Math.Min(frames-wave.End,amount));
            SetRange(wave.Start+distance,wave.End+distance,true);
        }

        void SetRange(int start, int end, bool reveal = false)
        {
            editRevision++;
            // Full playback can keep running while the user adjusts the cut.
            if (playback != null && playback.Control == preview) StopPreview();
            foreach (var lane in lanes)
            {
                if (!lane.Wave.HasPeaks) continue;
                lane.Wave.SetSelection(start,end);
            }
            if (reveal && timeline.Reveal(start,end)) DrawTimeline();
            if (detail != null && frames > TrackOverview.FineTrimThreshold)
            {
                if (detailStart < 0 || start < detailStart || end > detailStart + DetailFrames)
                {
                    detail.Tint = selected.Wave.Tint;
                    detailStart = Math.Max(0, Math.Min(frames - DetailFrames, (start + end - DetailFrames) / 2));
                    if (lanes.Length == 1) SizeTracks();
                    fineView.Reset();
                    DrawFineView();
                    detailTime.Visibility = detail.Visibility = Visibility.Visible;
                    if (playback != null) UpdatePlayhead();
                }
                else if (fineView.Reveal(start-detailStart,end-detailStart)) DrawFineView();
                detail.SetSelection(start - detailStart,end - detailStart);
            }
            if (selectionFrames != end - start)
            {
                selectionFrames = end - start;
                updating = true;
                length.Value = selectionFrames/44100.0;
                updating = false;
                UpdateEditButtons();
                bool tooLong = selectionFrames > Clips.DiscordLimit;
                discordWarning.Visibility = tooLong ? Visibility.Visible : Visibility.Collapsed;
                lengthLimit.Visibility = tooLong ? Visibility.Collapsed : Visibility.Visible;
                // A cut just one frame over the threshold would otherwise read 4.90 s.
                bool nearLimit = tooLong && Math.Round(length.Value,3) == Clips.DiscordLimit / (double)History.Rate;
                duration.Text = String.Format(nearLimit ? "{0:0.00###} s" : "{0:0.00#} s",length.Value);
            }
            range.Text = String.Format("Selection     {0:0.00#} s   →   {1:0.00#} s",start/44100.0,end/44100.0);
        }

        async void Export()
        {
            if (selected == null || destination != null || !export.IsEnabled || closing || quitAfterWrite) return;
            if (work >= 2) { Toast("Two file operations are already in progress."); return; }
            StopPreview();
            var button = export;
            button.IsEnabled = false;
            exporting = true;
            UpdateEditButtons();
            var mix = Included();
            var sources = mix.Select(l => l.Source).ToArray();
            var levels = mix.Select(l => l.Gain.Decibels).ToArray();
            int start = selected.Wave.Start, count = selected.Wave.End - start;
            int db = clipGain.Decibels;
            editRevision++;
            work++;
            try
            {
                bool imported = editing.Imported;
                string directory = imported ? Path.Combine(settings.Folder,"Exports") : editing.Folder;
                string name = mix.Length > 1 || mix[0].Added ? "Mix" : Clip.FileName(mix[0].File);
                if (imported && name.Length > 64) name = name.Substring(0,Char.IsHighSurrogate(name[63]) ? 63 : 64);
                string stamp = DateTime.Now.ToString(imported ? "yyyy-MM-dd HH-mm-ss-fff" : "HH-mm-ss-fff");
                string file = Path.Combine(directory, name + " - cut " + stamp + ".mp3");
                await Task.Run(() =>
                {
                    if (imported) Directory.CreateDirectory(directory);
                    Clips.Export(file,TrackMix.Cut(sources,start,count,levels),0,count,db);
                });
                if (button == export && lanes != null && !quitAfterWrite)
                {
                    Toast("New MP3 saved.");
                    if (!offline) Browse(file);
                }
            }
            catch (Exception e)
            {
                if (button == export && lanes != null && !quitAfterWrite) Toast(e.Message);
            }
            finally
            {
                if (button == export && lanes != null)
                {
                    exporting = false;
                    UpdateEditButtons();
                    button.IsEnabled = lanes.Any(l => l.Included);
                }
                Finished();
            }
        }
    }
}
