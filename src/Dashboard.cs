using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        static string Clock(int seconds) { return String.Format("{0:00}:{1:00}", seconds / 60, seconds % 60); }

        TextBlock Text(string value, bool small = false)
        {
            var t = new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (small) t.Style = Style("Small");
            return t;
        }

        Button Button(string text, Action click, string style = null)
        {
            var b = new Button { Content = text };
            if (style != null) b.Style = Style(style);
            b.Click += delegate { click(); };
            return b;
        }

        void Sync()
        {
            Btn("Folder").ToolTip = settings.Folder;
            SyncSounds();
            Label("SavePath").Text = settings.Folder;
            Label("SavePath").ToolTip = settings.Folder;
            Label("StartupState").Text = settings.StartWithWindows ? "On" : "Off";
            Box("StartupSwitch").Background = settings.StartWithWindows ? Color("Accent") : Color("Muted");
            Find<FrameworkElement>("StartupKnob").HorizontalAlignment = settings.StartWithWindows ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            Label("OptionsStatus").Text = settingsError ?? "Changes are saved automatically.";
            Label("OptionsStatus").Foreground = settingsError == null ? Color("Muted") : Brushes.Orange;
            var seconds = Find<TextBox>("Seconds");
            if (!seconds.IsKeyboardFocusWithin) seconds.Text = settings.Seconds.ToString();
            Label("SaveText").Text = "Save last " + settings.Seconds + "s";
            Btn("Minus").IsEnabled = settings.Seconds >= 6;
            Btn("Plus").IsEnabled = settings.Seconds <= History.MaxSeconds - 5;
            Btn("Save").IsEnabled = !Audio.Paused;
            Label("PauseIcon").Text = Audio.Paused ? "\uE768" : "\uE769";
            Label("PauseText").Text = Audio.Paused ? "Resume" : "Pause";
            Btn("Pause").ToolTip = Audio.Paused ? "Start a fresh replay buffer" : "Stop recording and clear the replay buffer";
            Box("Wave").ToolTip = "Last " + settings.Seconds + " seconds of PC and microphone audio";
            Label("Output").Text = Audio.EndpointOnly ? "Default output only" : "All outputs";
            Box("Switch").Background = settings.Separate ? Color("Accent") : Color("Muted");
            Find<FrameworkElement>("Knob").HorizontalAlignment = settings.Separate ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            var modes = new[] { "Off", "Open", "Hold" };
            for (int i = 0; i < 3; i++)
            {
                var b = Btn(modes[i]);
                b.Background = settings.Mode == i ? Color(i == 0 ? "Control" : "SoftAccent") : Brushes.Transparent;
                b.Foreground = settings.Mode == i ? Color(i == 0 ? "Ink" : "Accent") : Color("Muted");
            }
            Find<Grid>("MicOptions").Visibility = Box("MicMeter").Visibility = Show(settings.Mode > 0);
            Find<Grid>("TalkOptions").Visibility = Show(settings.Mode == 2);
            var dev = devices.FirstOrDefault(d => d.Id == (settings.Device ?? defaultInput));
            Label("Input").Text = settings.Device == null ? (dev == null ? "Windows default" : "Default  ·  " + dev.Name) :
                (dev == null ? "Selected microphone unavailable" : dev.Name);
            KeyLabels();
            RefreshApps();
            if (tray != null)
            {
                trayPause.Text = Audio.Paused ? "Resume" : "Pause and clear buffer";
                traySave.Text = "Save last " + settings.Seconds + "s";
                traySave.Enabled = !Audio.Paused;
                tray.Text = "JohnBeClippin  ·  " + (Audio.Paused ? "Paused" :
                    settings.Mode == 1 ? "Open mic" : settings.Mode == 2 ? "Push to talk" : "PC audio");
            }
            Render();
        }

        void RefreshApps()
        {
            var list = Panel("AppList");
            Find<ScrollViewer>("AppScroll").Visibility = Show(settings.Separate && !Audio.Paused);
            var active = Audio.Apps.OrderBy(a => a.Name).ToArray();
            if (meters.Count == active.Length && active.Length > 0 && active.All(c => meters.ContainsKey(c))) return;
            meters.Clear();
            list.Children.Clear();
            if (active.Length == 0)
            {
                var text = Text("App tracks appear when audio plays.", true);
                text.Margin = new Thickness(0,3,0,3);
                list.Children.Add(text);
            }
            foreach (var c in active)
            {
                var row = new Grid { Height = 26, ToolTip = c.Name + "  ·  Process " + c.Pid };
                var meter = new Wave { IsMeter = true, Width = 137, Height = 14, HorizontalAlignment = HorizontalAlignment.Right };
                var name = Text(c.Name,true);
                row.Children.Add(new System.Windows.Shapes.Ellipse { Width=5, Height=5, Fill=Color("Accent"),
                    Margin=new Thickness(1,0,0,0), HorizontalAlignment=HorizontalAlignment.Left });
                name.Margin = new Thickness(14,0,162,0);
                row.Children.Add(name);
                row.Children.Add(meter);
                list.Children.Add(row);
                meters.Add(c,meter);
            }
        }

        void Render()
        {
            long now = History.Now;
            if (Panel("Home").Visibility != Visibility.Visible) return;
            string status = Audio.Paused ? "Paused" : Audio.Pc != null && Audio.Pc.Ready ? "Buffering" :
                Audio.Pc != null && Audio.Pc.Error != null ? "PC audio unavailable" : "Starting audio";
            string error = hotkeyError ?? settingsError;
            if (!Audio.Paused)
            {
                if (Audio.Mic != null && Audio.Mic.Error != null)
                    error = "Microphone unavailable. Check your input and Windows microphone permissions. " + Audio.Mic.Error;
                if (Audio.Pc != null && Audio.Pc.Error != null) error = Audio.Pc.Error;
                if (error == null && settings.Separate)
                {
                    var failed = Audio.Apps.FirstOrDefault(c => c.Error != null);
                    if (failed != null) error = failed.Name + " could not be isolated. " + failed.Error;
                    else if (Audio.DiscoveryError != null) error = "App detection unavailable. " + Audio.DiscoveryError;
                }
                if (error == null && Audio.EndpointOnly)
                    error = "Using the default playback device. All-output capture requires Windows 11.";
            }
            if (settings.Mode == 2)
            {
                int active = Audio.Mic != null && Audio.Mic.Ready && Audio.Mic.Speaking ? heldSlots : 0;
                Btn("Talk").Foreground = (active & 1) != 0 ? Color("Mint") : Color("Ink");
                Btn("DiscordTalk").Foreground = (active & 2) != 0 ? Color("Mint") : Color("Ink");
            }
            if (settings.Mode > 0)
            {
                var input = Audio.Mic;
                bool ready = !Audio.Paused && input != null && input.Ready;
                bool open = ready && (settings.Mode == 1 || input.Speaking);
                bool signal = open && input.Buffer.HasSignal(now - History.Rate / 3);
                long first = Math.Max(Audio.Since,now - (long)Audio.Seconds * History.Rate);
                bool buffered = ready && !open && input.Buffer.HasSignal(first);
                bool silentHold = ready && !open && !buffered && Volatile.Read(ref input.Buffer.HeldThrough) > first;
                var badge = Label("MicStatus");
                badge.Foreground = signal || buffered ? Color("Mint") :
                    open || silentHold ? Wave.MarkerColor : Color("Muted");
                badge.Text = Audio.Paused ? "Paused" : !ready ? "Waiting for mic" :
                    buffered ? "Mic in replay" : silentHold ? "No mic signal" :
                    !open ? "Waiting for key" : signal ? "Mic live" :
                    settings.Mode == 2 ? "Key held · no signal" : "No signal";
            }
            Label("Issue").Visibility = Show(error != null);
            Label("Issue").Text = error ?? "";
            Label("Status").Text = status;
            Find<System.Windows.Shapes.Ellipse>("Light").Fill = Label("Status").Foreground =
                status == "Buffering" ? Color("Mint") : Color("Muted");
            int elapsed = Audio.Paused ? 0 : Math.Min(Audio.Seconds, (int)((now - Audio.Since) / History.Rate));
            Label("Time").Text = Clock(elapsed) + " / " + Clock(settings.Seconds);
            live.Live(Audio, now);
            pc.Meter(Audio.Pc, now);
            mic.Meter(Audio.Mic, now);
            foreach (var entry in meters) entry.Value.Meter(entry.Key, now);
        }

        volatile int countRevision;

        void CountSavedClips(ClipLibrary index, Clip[] recent)
        {
            int revision = ++countRevision;
            int shown = recent.Length;
            int older = index == null ? 0 : index.OlderFolders(recent);
            var badge = Label("RecentClipCount");
            if (older <= 0)
            {
                badge.Text = shown.ToString();
                badge.ToolTip = "Total saved clips in this folder";
                return;
            }

            // A save, delete or folder change can supersede a slow disk scan.
            badge.Text = "…";
            badge.ToolTip = "Counting saved clips…";
            Func<bool> stale = () => revision != countRevision || closing;
            ThreadPool.QueueUserWorkItem(delegate
            {
                int total = shown + index.CountOlder(older,stale);
                if (stale()) return;
                badge.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (stale()) return;
                    badge.Text = total.ToString();
                    badge.ToolTip = total > shown ? String.Format("Showing the newest {0} of {1} saved clips",shown,total) :
                        "Total saved clips in this folder";
                }));
            });
        }

        void Reload()
        {
            var library = Panel("Library");
            library.Children.Clear();
            Clip[] entries;
            ClipLibrary index = null;
            try
            {
                index = new ClipLibrary(settings.Folder);
                entries = index.Recent();
            }
            catch (Exception e) { Toast(e.Message); entries = new Clip[0]; }
            CountSavedClips(index,entries);
            if (previousClip != null) UpdateNavigation(index);
            else if (destination != null) editorLibrary = index;
            if (entries.Length == 0)
            {
                var empty = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                var icon = Text("\uE8D6");
                icon.Style = Style("Symbol");
                icon.FontSize = 21;
                icon.Foreground = Color("Accent");
                empty.Children.Add(icon);
                empty.Children.Add(Text("Save a clip or drop audio here to get started.", true));
                library.Children.Add(empty);
            }
            foreach (var clip in entries)
            {
                var row = new DockPanel { Margin = new Thickness(14,12,14,12) };
                var remove = Button("", () => AskDelete(clip), "Quiet");
                remove.Content = new System.Windows.Shapes.Path { Style = Style("TrashMark") };
                remove.Margin = new Thickness(8,0,0,0);
                remove.Padding = new Thickness(0);
                remove.Width = remove.Height = 36;
                remove.ToolTip = "Delete clip";
                System.Windows.Automation.AutomationProperties.SetName(remove, "Delete " + clip.Title);
                System.Windows.Automation.AutomationProperties.SetAutomationId(remove, "DeleteClip");
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                var go = Button("Trim & export", () => Edit(clip),"Quiet");
                go.Background = Color("Subtle");
                go.MinHeight = 36;
                go.Foreground = Color("Accent");
                go.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(go,Dock.Right);
                row.Children.Add(go);
                var folder = Button("", () => Browse(File.Exists(clip.MainMp3) ? clip.MainMp3 : clip.Folder),"Quiet");
                folder.Content = new System.Windows.Shapes.Path { Style = Style("FolderMark") };
                folder.ToolTip = "Show in folder";
                folder.Margin = new Thickness(4,0,7,0);
                DockPanel.SetDock(folder,Dock.Right);
                row.Children.Add(folder);
                var play = new Button { Content = "\uE768", Background = Color("SoftAccent"), Foreground = Color("Accent") };
                System.Windows.Automation.AutomationProperties.SetAutomationId(play, "PlayClip");
                play.Width = play.Height = 38;
                play.FontFamily = new FontFamily("Segoe MDL2 Assets");
                play.Padding = new Thickness(0);
                play.ToolTip = "Play the full clip";
                play.Margin = new Thickness(0,0,12,0);
                DockPanel.SetDock(play,Dock.Left);
                row.Children.Add(play);
                var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = Text(clip.DisplayTime());
                title.FontWeight = FontWeights.SemiBold;
                lines.Children.Add(title);
                var names = Text(String.Join("  ·  ", clip.Tracks.Select(Clip.FileName)
                    .Where(n => n != "Full mix" || clip.Tracks.Length == 1)
                    .Select(n => n == "Microphone" ? "You" : n.Replace("App - ",""))),true);
                names.ToolTip = names.Text;
                names.Margin = new Thickness(0,2,0,0);
                lines.Children.Add(names);
                var progress = new LibraryProgress(lines,names,play);
                play.Click += delegate { PlayClip(clip,progress); };
                if (currentPreview == clip.Folder)
                {
                    playback.Library = progress;
                    progress.SetPlaying(true);
                    UpdatePlayhead();
                }
                row.Children.Add(lines);
                if (library.Children.Count > 0) library.Children.Add(new Border { Height=1, Background = Color("Rule") });
                library.Children.Add(row);
            }
        }
    }
}
