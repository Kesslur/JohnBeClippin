using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        internal Action<short[], CancellationToken> SoundOutput;
        const int ToneFrames = 3 * History.Rate;
        CancellationTokenSource playingTone;
        readonly SemaphoreSlim soundSlot = new SemaphoreSlim(1,1);
        bool pickingTone;
        string cachedTonePath, toneWarning;
        short[] cachedTone;

        void SetupSounds()
        {
            if (!offline) SoundOutput = ClipSound.Play;
            On("ToneChoice", ChooseTone);
            On("ToneCustom", PickTone);
            On("TonePreview", () => PlayTone(true));
            var slider = Find<Slider>("ToneVolume");
            slider.Value = settings.SoundVolume;
            slider.ValueChanged += delegate
            {
                int level = (int)Math.Round(slider.Value);
                if (level == settings.SoundVolume) return;
                settings.SoundVolume = level;
                if (level == 0 && playingTone != null) playingTone.Cancel();
                SyncSounds();
                if (!slider.IsMouseCaptureWithin) Changed();
            };
            slider.LostMouseCapture += delegate { Changed(); };
        }

        void SyncSounds()
        {
            bool custom = settings.SaveSound == "Custom";
            bool enabled = settings.SaveSound != "Off";
            Label("ToneName").Text = custom ? Path.GetFileName(settings.CustomSound) : settings.SaveSound;
            Btn("ToneChoice").ToolTip = custom ? settings.CustomSound : "Select a sound or turn it off";
            Btn("ToneChoice").IsEnabled = Btn("ToneCustom").IsEnabled = !pickingTone;
            Btn("TonePreview").IsEnabled = enabled && !pickingTone && settings.SoundVolume > 0 && playingTone == null;
            Find<Slider>("ToneVolume").IsEnabled = enabled;
            Label("ToneLevel").Text = settings.SoundVolume + "%";
            var hint = Label("ToneHint");
            hint.Text = pickingTone ? "Checking audio…" : toneWarning ??
                (custom ? "Plays up to the first 3 seconds of the file." : "");
            hint.Foreground = toneWarning == null ? Color("Muted") : System.Windows.Media.Brushes.Orange;
            hint.Visibility = Show(hint.Text.Length > 0);
        }

        void ChooseTone()
        {
            var menu = new ContextMenu { PlacementTarget = Btn("ToneChoice"), Placement = PlacementMode.Bottom };
            foreach (string name in ClipSound.Names) AddTone(menu,name,name);
            if (settings.CustomSound != null) AddTone(menu,"Custom",Path.GetFileName(settings.CustomSound));
            menu.Items.Add(new Separator());
            AddTone(menu,"Off","Off");
            menu.IsOpen = true;
        }

        void AddTone(ContextMenu menu, string name, string label)
        {
            var item = new MenuItem { Header = new TextBlock { Text = label, MaxWidth = 295,
                TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = name == settings.SaveSound };
            item.Click += delegate { SetTone(name); };
            menu.Items.Add(item);
        }

        internal void SetTone(string name)
        {
            if (playingTone != null) playingTone.Cancel();
            settings.SaveSound = name;
            toneWarning = null;
            Changed();
        }

        async void PickTone()
        {
            try
            {
                string file = PickAudioFile("Choose a clip saved sound");
                if (file != null) await SelectCustomSound(file);
            }
            catch (Exception e) { Toast(e.Message); }
        }

        static short[] ReadSound(string file)
        {
            return ClipSound.Prepare(AudioFile.Decode(file, ToneFrames, true, CancellationToken.None));
        }

        internal async Task SelectCustomSound(string file)
        {
            if (pickingTone || closing) return;
            pickingTone = true;
            toneWarning = null;
            SyncSounds();
            try
            {
                var samples = await Task.Run(() => ReadSound(file));
                if (closing) return;
                cachedTone = samples;
                cachedTonePath = settings.CustomSound = file;
                SetTone("Custom");
            }
            catch (Exception e) { toneWarning = "Kept your previous sound. " + e.Message; }
            finally
            {
                pickingTone = false;
                if (!closing) SyncSounds();
            }
        }

        // Notify only after the save has been published. Cues have their own
        // output handle, so they can never stop the editor's SoundPlayer.
        async void PlayTone(bool previewSound)
        {
            var play = SoundOutput;
            string name = settings.SaveSound, file = settings.CustomSound;
            int volume = settings.SoundVolume;
            if (play == null || closing || name == "Off" || volume == 0) return;
            // A new save restarts a long custom cue. Avoid layering sounds or
            // accumulating a playback queue during rapid saves.
            if (playingTone != null) playingTone.Cancel();
            var current = playingTone = new CancellationTokenSource();
            var token = current.Token;
            bool acquired = false;
            SyncSounds();
            short[] cached = file == cachedTonePath ? cachedTone : null;
            string problem = null;
            try
            {
                await soundSlot.WaitAsync(token);
                acquired = true;
                await Task.Run(() =>
                {
                    short[] samples;
                    if (name == "Custom")
                    {
                        try { samples = cached ?? (cached = ReadSound(file)); }
                        catch (Exception)
                        {
                            problem = "Custom file unavailable. Using Chime until you choose another file.";
                            samples = ClipSound.Make(0);
                        }
                    }
                    else samples = ClipSound.Make(Array.IndexOf(ClipSound.Names,name));
                    if (volume < 100)
                    {
                        var adjusted = new short[samples.Length];
                        for (int i = 0; i < samples.Length; i++) adjusted[i] = (short)(samples[i] * volume / 100);
                        samples = adjusted;
                    }
                    token.ThrowIfCancellationRequested();
                    play(samples,token);
                },token);
                if (name == "Custom" && cached != null && settings.CustomSound == file && cachedTonePath != file)
                {
                    cachedTonePath = file;
                    cachedTone = cached;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { problem = e.Message; }
            finally
            {
                if (acquired) soundSlot.Release();
                if (playingTone == current)
                {
                    playingTone = null;
                    if (!closing)
                    {
                        if (settings.SaveSound == name && settings.CustomSound == file)
                            toneWarning = problem;
                        SyncSounds();
                        if (previewSound && problem != null) Toast(problem);
                    }
                }
                current.Dispose();
            }
        }
    }
}
