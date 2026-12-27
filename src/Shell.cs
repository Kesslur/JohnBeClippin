using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        public readonly Window Window;
        readonly Settings settings;
        internal readonly Recorder Audio;
        readonly bool offline;
        readonly Wave live = new Wave(), pc = new Wave { IsMeter = true }, mic = new Wave { IsMeter = true };
        readonly DispatcherTimer animation = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
        readonly DispatcherTimer timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        readonly Dictionary<Channel,Wave> meters = new Dictionary<Channel,Wave>();
        Discovery monitor;
        List<AudioDevice> devices = new List<AudioDevice>();
        string defaultInput, hotkeyError, settingsError;
        int work;
        bool closing, quitAfterWrite, bound;
        volatile int binding;
        IntPtr handle;
        Forms.NotifyIcon tray;
        Forms.ToolStripItem trayPause, traySave;
        const int ActionId = 81;

        T Find<T>(string id) where T : FrameworkElement { return (T)Window.FindName(id); }
        Button Btn(string id) { return Find<Button>(id); }
        TextBlock Label(string id) { return Find<TextBlock>(id); }
        Border Box(string id) { return Find<Border>(id); }
        StackPanel Panel(string id) { return Find<StackPanel>(id); }
        Brush Color(string key) { return (Brush)Window.Resources[key]; }
        Style Style(string key) { return (Style)Window.Resources[key]; }
        static Visibility Show(bool value) { return value ? Visibility.Visible : Visibility.Collapsed; }
        void On(string name, Action run) { Btn(name).Click += delegate { run(); }; }

        public Shell(Settings options, bool testMode, bool updated = false)
        {
            settings = options;
            settingsError = options.Warning;
            offline = testMode;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            ConfigureWindow();
            Brand.Apply(Window);
            var icon = Brand.TrayIcon();
            if (!offline) PlaybackOutput = AudioPlayback.Run;
            Audio = new Recorder(settings.Seconds) { Separate = settings.Separate, MicMode = settings.Mode,
                MicId = settings.Device, IsHeld = TalkHeld };
            Box("Wave").Child = live;
            Box("PcMeter").Child = pc;
            Box("MicMeter").Child = mic;
            Window.SourceInitialized += delegate
            {
                if (offline) return;
                handle = new WindowInteropHelper(Window).Handle;
                HwndSource.FromHwnd(handle).AddHook(HandleMessage);
                Bind(settings.Hotkey);
                CreateTray(icon);
                monitor = new Discovery(Window.Dispatcher, Discover);
                if (!settings.Paused) Audio.Resume();
                monitor.Update(Audio, settings.DiscordAuto && settings.DiscordEnabled);
                Sync();
                if (hotkeyError != null || settingsError != null) Toast(hotkeyError ?? settingsError);
                else if (updated) Toast("Updated to JohnBeClippin v" + UpdateInstaller.Current.ToString(3));
            };
            Window.IsVisibleChanged += delegate
            {
                if (offline) return;
                if (Window.IsVisible) animation.Start();
                else animation.Stop();
            };
            Window.Deactivated += delegate { CancelBinding(); };
            Window.PreviewKeyDown += KeyPressed;
            Window.PreviewKeyUp += KeyReleased;
            Window.PreviewMouseDown += MousePressed;
            Window.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (installing) { e.Cancel = true; return; }
                DismissOffer();
                CancelUpdate();
                CommitLength();
                if (work > 0)
                {
                    quitAfterWrite = true;
                    e.Cancel = true;
                    Toast("Finishing the current export before closing.");
                }
            };
            Window.Closed += delegate
            {
                closing = true;
                mouseTalk.Configure(handle,0);
                animation.Stop(); timeout.Stop();
                if (bound) Shortcuts.UnregisterHotKey(handle, ActionId);
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
                if (pendingRead != null) pendingRead.Cancel();
                if (addRead != null) addRead.Cancel();
                if (playingTone != null) playingTone.Cancel();
                StopPreview();
                Audio.Dispose();
                if (monitor != null) monitor.Dispose();
                icon.Dispose();
            };
            On("Exit", Window.Close);
            On("CancelDelete", DismissDelete);
            On("ConfirmDelete", DeleteSelected);
            Box("DeleteBackdrop").MouseLeftButtonDown += delegate { DismissDelete(); };
            On("Minimize", Hide);
            On("Pause", Toggle);
            On("Save", Save);
            SetupUpdates(updated);
            SetupSounds();
            SetupOpenClip();
            On("Folder", () => Browse(settings.Folder));
            On("Preferences", () => Options(!Find<Grid>("Options").IsVisible));
            On("Done", () => Options(false));
            On("License", () => LicenseView(Find<TextBox>("LicenseText").Visibility != Visibility.Visible));
            On("Startup", ToggleStartup);
            Box("OptionsBackground").MouseLeftButtonDown += delegate { Options(false); };
            On("Location", ChooseFolder);
            On("Hotkey", () => BeginBinding(1));
            On("Talk", () => BeginBinding(2));
            On("DiscordTalk", () => BeginBinding(3));
            On("DiscordAuto", ToggleDiscordAuto);
            On("ToggleDiscord", () => ToggleTalk(true));
            On("ToggleGame", () => ToggleTalk(false));
            On("ClearDiscord", () => ClearTalk(true));
            On("ClearGame", () => ClearTalk(false));
            On("Device", SelectDevice);
            On("Off", () => SetMic(0, settings.Device));
            On("Open", () => SetMic(1, settings.Device));
            On("Hold", () => SetMic(2, settings.Device));
            On("Split", delegate
            {
                Audio.Separate = settings.Separate = !Audio.Separate;
                if (!Audio.Separate) Audio.ClearApps();
                Changed();
            });
            On("Minus", () => Step(-5));
            On("Plus", () => Step(5));
            var field = Find<TextBox>("Seconds");
            field.ToolTip = "Type 1 to " + History.MaxSeconds + " seconds";
            field.GotKeyboardFocus += delegate { field.SelectAll(); };
            field.LostKeyboardFocus += delegate { CommitLength(); };
            field.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CommitLength(); Btn("Save").Focus(); e.Handled = true; }
                if (e.Key == Key.Escape) { field.Text = settings.Seconds.ToString(); Btn("Save").Focus(); e.Handled = true; }
                if (e.Key == Key.Up || e.Key == Key.Down)
                {
                    CommitLength();
                    Step(e.Key == Key.Up ? 5 : -5);
                    field.SelectAll();
                    e.Handled = true;
                }
            };
            timeout.Tick += delegate { Box("Notice").Visibility = Visibility.Collapsed; timeout.Stop(); };
            Box("Notice").MouseLeftButtonDown += delegate { Box("Notice").Visibility = Visibility.Collapsed; };
            animation.Tick += delegate { Render(); };
            Sync();
            Reload();
        }

        void CreateTray(System.Drawing.Icon icon)
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open JohnBeClippin", null, delegate { Restore(); });
            traySave = menu.Items.Add("Save clip", null, delegate { Save(); });
            trayPause = menu.Items.Add("Pause", null, delegate { Toggle(); });
            menu.Items.Add("Clips folder", null, delegate { Browse(settings.Folder); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Window.Close(); });
            tray = new Forms.NotifyIcon { Icon = icon, Text = "JohnBeClippin", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) Restore(); };
            tray.BalloonTipClicked += delegate { Restore(); };
        }

        void Hide()
        {
            if (tray == null || installing) return;
            CancelUpdate();
            DismissDelete();
            CommitLength();
            Window.Hide();
        }

        public void Restore()
        {
            if (closing) return;
            if (!Window.IsVisible) Reload();
            if (Window.WindowState == WindowState.Minimized)
                Window.WindowState = settings.WindowMaximized ? WindowState.Maximized : WindowState.Normal;
            Window.Show();
            Window.Activate();
            Sync();
        }

        void Toast(string text)
        {
            if (closing) return;
            if (!Window.IsVisible && tray != null)
            {
                tray.ShowBalloonTip(2400, "JohnBeClippin", text, Forms.ToolTipIcon.Info);
                return;
            }
            Label("Message").Text = text;
            Box("Notice").Visibility = Visibility.Visible;
            timeout.Stop();
            timeout.Start();
        }

        void Changed()
        {
            try { settings.Save(); settingsError = null; }
            catch (Exception e) { settingsError = "Could not store your settings. " + e.Message; }
            if (monitor != null) monitor.Update(Audio, settings.DiscordAuto && settings.DiscordEnabled);
            Sync();
        }

        void LicenseView(bool open)
        {
            var text = Find<TextBox>("LicenseText");
            if (open)
            {
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE")))
                    text.Text = "JohnBeClippin © 2026 Kesslur\nGPLv3 with no warranty\n" +
                        "https://github.com/Kesslur/JohnBeClippin\n\n" + reader.ReadToEnd();
                text.ScrollToHome();
            }
            else text.Clear();
            text.Visibility = Show(open);
            Panel("SettingsForm").Visibility = Show(!open);
            Btn("License").Content = open ? "Back to settings" : "GPLv3 license";
        }

        void Options(bool open)
        {
            if (!open) { CancelUpdate(); LicenseView(false); }
            Find<Grid>("Options").Visibility = Show(open);
            Find<ScrollViewer>("Scroll").IsEnabled = !open;
            if (open)
            {
                Box("Notice").Visibility = Visibility.Collapsed;
                if (updateRequest == null && offeredUpdate == null) UpdateStatus(UpdateHint);
                Btn("Startup").Focus();
            }
            else Btn("Preferences").Focus();
        }

        void ToggleStartup()
        {
            bool before = settings.StartWithWindows;
            bool integrate = !offline && settings.StoragePath != null;
            try
            {
                if (integrate) Startup.SetEnabled(!before);
                settings.StartWithWindows = !before;
                settings.Save();
                settingsError = null;
            }
            catch (Exception e)
            {
                settings.StartWithWindows = before;
                settingsError = "Could not change startup. " + e.Message;
                if (integrate)
                    try { Startup.SetEnabled(before); }
                    catch (Exception) { settingsError += " Check Windows Startup Apps."; }
            }
            Sync();
        }

        void CommitLength()
        {
            int number;
            if (!Int32.TryParse(Find<TextBox>("Seconds").Text, out number) || number < 1 || number > History.MaxSeconds)
            {
                Toast("Clip length must be between 1 and " + History.MaxSeconds + " seconds.");
                number = settings.Seconds;
            }
            Length(number);
        }

        void Step(int by)
        {
            int next = settings.Seconds + by;
            if (next >= 1 && next <= History.MaxSeconds) Length(next);
        }

        void Length(int seconds)
        {
            seconds = Math.Max(1, Math.Min(History.MaxSeconds, seconds));
            Find<TextBox>("Seconds").Text = seconds.ToString();
            if (seconds == settings.Seconds) return;
            Audio.SetDuration(seconds);
            settings.Seconds = seconds;
            Changed();
        }

        void Toggle()
        {
            if (Audio.Paused) { if (!offline) Audio.Resume(); }
            else
            {
                Audio.Pause();
                // Resume with a fresh read in case Discord changed while paused.
                detectedDiscord = null;
            }
            Audio.DiscoveryError = null;
            settings.Paused = Audio.Paused;
            Changed();
        }

        void SetMic(int mode, string id)
        {
            if (settings.Mode != mode) detectedDiscord = null;
            settings.Mode = mode;
            settings.Device = id;
            Audio.SetMic(mode, id);
            Changed();
        }

        ContextMenu Picker(Button target)
        {
            return new ContextMenu { Style = Style("Picker"), PlacementTarget = target,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                MinWidth = Math.Min(560,Math.Max(190,target.ActualWidth)), MaxHeight = 360, MaxWidth = 560 };
        }

        void SelectDevice()
        {
            var menu = Picker(Btn("Device"));
            foreach (var d in new[] { new AudioDevice { Name = "Windows default" } }.Concat(devices))
            {
                var item = new MenuItem { Header = d.Name, IsChecked = d.Id == settings.Device };
                item.Click += delegate { SetMic(settings.Mode, d.Id); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        void ChooseFolder()
        {
            try
            {
                var folder = FirstRun.PickFolder(Window, settings.Folder);
                if (folder == null) return;
                FirstRun.SaveFolder(settings, folder);
                settingsError = null;
                Options(false);
                Home();
                Reload();
                Toast("Clips will be saved in " + settings.Folder);
            }
            catch (Exception e) { settingsError = e.Message; }
            Sync();
        }

        void Browse(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + Path.GetFullPath(path) + "\"");
                else
                {
                    if (path == settings.Folder) Directory.CreateDirectory(path);
                    if (!Directory.Exists(path)) throw new DirectoryNotFoundException("This clip has moved or been deleted.");
                    Process.Start("explorer.exe", "\"" + Path.GetFullPath(path) + "\"");
                }
            }
            catch (Exception e) { Toast(e.Message); }
        }

        void Discover(Discovery.State state)
        {
            if (state.DiscordKey.HasValue && settings.DiscordAuto && settings.Mode == 2)
                SetDetectedDiscord(state.DiscordKey.Value);
            // The first scan reports the endpoint the recorder just opened.
            bool inputChanged = defaultInput != null && defaultInput != state.Input;
            defaultInput = state.Input;
            if (state.Devices != null) devices = state.Devices;
            bool fallback = Audio.EndpointOnly;
            Audio.DiscoveryError = state.Error;
            Audio.Refresh(state.Apps, state.Output, inputChanged);
            if (!fallback && Audio.EndpointOnly) monitor.Update(Audio, settings.DiscordAuto && settings.DiscordEnabled);
            if (Window.IsVisible) Sync();
        }

        IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (message == 0x00FF) // WM_INPUT
            {
                int key = mouseTalk.Read(lp);
                if (key != 0 && binding >= 2 && Window.IsActive)
                {
                    pendingModifier = 0;
                    Assign(Shortcuts.WithModifiers(key),true);
                }
                // Leave unhandled so Windows can perform raw input cleanup.
            }
            else if (message == 0x00FE && wp.ToInt32() == 2) // WM_INPUT_DEVICE_CHANGE, removal
                mouseTalk.Remove(lp);
            else if (message == 0x02B1 || message == 0x0218) // Session or power transition
                mouseTalk.Reset();
            else if (message == 0x0312 && wp.ToInt32() == ActionId)
            {
                handled = true;
                if (binding == 0) Save();
            }
            return IntPtr.Zero;
        }

        void Bind(int combo)
        {
            if (bound) Shortcuts.UnregisterHotKey(handle, ActionId);
            bound = !offline && Shortcuts.Register(handle, ActionId, combo);
            hotkeyError = bound || offline ? null : Shortcuts.Label(combo) + " is unavailable. Choose another save hotkey.";
        }

        void BeginBinding(int which)
        {
            if (binding == which) { CancelBinding(); return; }
            if (bound) { Shortcuts.UnregisterHotKey(handle, ActionId); bound = false; }
            pendingModifier = 0;
            binding = which;
            KeyLabels();
        }

        void CancelBinding()
        {
            if (binding == 0) return;
            binding = 0;
            Bind(settings.Hotkey);
            KeyLabels();
        }

        void KeyPressed(object sender, KeyEventArgs e)
        {
            if (deleteRequest != null && e.Key == Key.Escape)
            { DismissDelete(); e.Handled = true; return; }
            if (binding == 0)
            {
                if (HandleEditKey(e)) { e.Handled = true; return; }
                if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control && CanOpenClip())
                {
                    e.Handled = true;
                    if (!e.IsRepeat) PickClip();
                    return;
                }
                if (e.Key == Key.Escape && Find<Grid>("Options").Visibility == Visibility.Visible)
                { Options(false); e.Handled = true; return; }
                if (e.Key == Key.Escape && Panel("Editor").Visibility == Visibility.Visible) Home();
                return;
            }
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { CancelBinding(); return; }
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0 || e.IsRepeat) return;
            if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0)
            { pendingModifier = 0; Toast("Choose a shortcut without the Windows key."); return; }
            if (Shortcuts.IsModifier(vk))
            {
                if (binding != 1) pendingModifier = pendingModifier == 0 ? vk : -1;
                return;
            }
            pendingModifier = 0;
            Assign(Shortcuts.WithModifiers(vk), true);
        }

        void KeyReleased(object sender, KeyEventArgs e)
        {
            if (binding < 2 || pendingModifier <= 0) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (KeyInterop.VirtualKeyFromKey(key) == pendingModifier)
            {
                e.Handled = true;
                int combo = pendingModifier;
                pendingModifier = 0;
                Assign(combo);
            }
        }

        void MousePressed(object sender, MouseButtonEventArgs e)
        {
            if (binding == 0) return;
            int mouse = e.ChangedButton == MouseButton.Middle ? 4 : e.ChangedButton == MouseButton.XButton1 ? 5 :
                e.ChangedButton == MouseButton.XButton2 ? 6 : 0;
            if (binding >= 2 && mouse != 0) { e.Handled = true; pendingModifier = 0; Assign(Shortcuts.WithModifiers(mouse), true); }
            else CancelBinding();
        }

        internal void Assign(int combo, bool keyDown = false)
        {
            if (binding == 0) return;
            if (!Shortcuts.Valid(combo, binding != 1)) { Toast("Choose another key. Esc cancels."); return; }
            if (binding == 1 ? (Shortcuts.Conflicts(combo, settings.TalkKey) || Shortcuts.Conflicts(combo, DiscordKey))
                             : Shortcuts.Conflicts(settings.Hotkey, combo))
            { Toast("Choose different keys for saving and talking."); return; }
            if (binding == 1)
            {
                Bind(combo);
                if (bound || offline) settings.Hotkey = combo;
                else { Toast(hotkeyError); Bind(settings.Hotkey); }
            }
            else
            {
                Volatile.Write(ref waitForRelease, keyDown ? combo & 255 : 0);
                if (binding == 2) settings.TalkKey = combo;
                else
                {
                    settings.DiscordAuto = false;
                    settings.DiscordKey = combo;
                    detectedDiscord = null;
                }
                UpdateTalkKeys();
                Bind(settings.Hotkey);
            }
            binding = 0;
            Changed();
        }

        void KeyLabels()
        {
            Btn("Hotkey").Content = binding == 1 ? "Press keys…" : Shortcuts.Label(settings.Hotkey);
            UpdateTalkKeys();
            Btn("Hotkey").FontSize = Btn("Hotkey").Content.ToString().Length > 16 ? 12 : 14;
        }

        internal async void Save()
        {
            if (quitAfterWrite || closing || installing) return;
            CommitLength();
            if (work >= 2) { Toast("Two file operations are already in progress."); return; }
            var take = Audio.Mark();
            if (take == null) { Toast(Audio.Paused ? "Resume recording to save a clip." : "Audio is starting. Try again in a moment."); return; }
            string root = settings.Folder;
            work++;
            try
            {
                var clip = await Task.Run(() => Clips.Save(take, root));
                PlayTone(false);
                if (root == settings.Folder) Reload();
                // A Windows success balloon can add a second, unconfigurable system sound.
                if (clip.Warning != null || Window.IsVisible || tray == null)
                    Toast(clip.Warning ?? String.Format("Saved {0:0.0}s  ·  {1}  ·  {2}", take.Frames / 44100.0,
                        clip.Tracks.Length == 1 ? "1 track" : clip.Tracks.Length + " tracks", Path.GetFileName(clip.MainMp3)));
                else
                    tray.Text = "JohnBeClippin  ·  Saved " + take.Time.ToString("T");
            }
            catch (Exception e) { Toast(e.Message); }
            finally { Finished(); }
        }

        void Finished()
        {
            work--;
            if (work == 0 && quitAfterWrite) Window.Close();
        }
    }
}
