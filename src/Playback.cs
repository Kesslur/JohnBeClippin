using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        sealed class LibraryProgress
        {
            readonly Button button;
            readonly TextBlock names, time;
            readonly DockPanel panel;
            readonly ProgressBar bar;

            public LibraryProgress(StackPanel lines, TextBlock names, Button button)
            {
                this.button = button;
                this.names = names;
                panel = new DockPanel { Visibility = Visibility.Collapsed, Height = 20, Margin = new Thickness(0,1,6,0) };
                time = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10,0,0,0) };
                DockPanel.SetDock(time,Dock.Right);
                panel.Children.Add(time);
                bar = new ProgressBar { Maximum = 1, Height = 4, BorderThickness = new Thickness(0),
                    Background = Brushes.DimGray, Foreground = Wave.MarkerColor, VerticalAlignment = VerticalAlignment.Center };
                panel.Children.Add(bar);
                lines.Children.Add(panel);
                SetPlaying(false);
            }

            internal void SetPlaying(bool on)
            {
                panel.Visibility = Show(on);
                names.Visibility = Show(!on);
                string hint = on ? "Stop playback" : "Play the full clip";
                AutomationProperties.SetName(button,hint);
                button.ToolTip = hint;
                button.Content = on ? "\uE71A" : "\uE768";
            }

            internal void Update(int frame, int total)
            {
                bar.Value = (double)frame / total;
                time.Text = Elapsed(frame) + " / " + Elapsed(total);
            }
        }

        sealed class PlaybackRun
        {
            internal readonly CancellationTokenSource Cancellation = new CancellationTokenSource();
            internal readonly DispatcherTimer Timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            internal Button Control;
            internal string Folder, Description;
            internal LibraryProgress Library;
            internal int Start;
            internal volatile int Position, Total;
        }

        PlaybackRun playback;
        readonly SemaphoreSlim playbackSlot = new SemaphoreSlim(1,1);
        internal Action<Stream,int,Action<int>,CancellationToken> PlaybackOutput;
        string currentPreview { get { return playback == null ? null : playback.Folder; } }

        static string Elapsed(int frame)
        {
            int hundredths = (int)Math.Round(frame * 100.0 / History.Rate);
            return String.Format("{0}:{1:00}.{2:00}",hundredths/6000,hundredths/100%60,hundredths%100);
        }

        void UpdatePlayhead()
        {
            var run = playback;
            if (run == null || run.Total < 1) return;
            int at = Math.Min(run.Position,run.Total);
            if (run.Library != null) { run.Library.Update(at,run.Total); return; }
            int absolute = run.Start + at;
            foreach (var lane in lanes) lane.Wave.ShowPosition(absolute);
            if (detail != null && detail.HasPeaks) detail.ShowPosition(absolute - detailStart);
            trackLabel.Text = Elapsed(absolute) + " / " + Elapsed(frames);
        }

        void StopPreview()
        {
            var run = playback;
            if (run == null) return;
            playback = null;
            run.Timer.Stop();
            run.Cancellation.Cancel();
            if (run.Library != null) { run.Library.SetPlaying(false); return; }
            run.Control.Content = run.Control == preview ? "Preview" : "Play";
            run.Control.ToolTip = run.Description;
            AutomationProperties.SetName(run.Control,run.Description);
            foreach (var lane in lanes) lane.Wave.ShowPosition(-1);
            if (detail != null) detail.ShowPosition(-1);
            trackLabel.Text = TrackCount();
            trackLabel.ClearValue(TextBlock.ForegroundProperty);
            trackLabel.ClearValue(TextBlock.FontSizeProperty);
            trackLabel.ClearValue(TextBlock.FontFamilyProperty);
        }

        void PlayClip(Clip clip, LibraryProgress row)
        {
            if (currentPreview == clip.Folder) { StopPreview(); return; }
            StopPreview();
            row.SetPlaying(true);
            var run = new PlaybackRun { Folder = clip.Folder, Library = row };
            StartPlayback(run, delegate
            {
                var stream = File.OpenRead(clip.Tracks[0]);
                try
                {
                    using (var reader = new BinaryReader(stream,System.Text.Encoding.UTF8,true))
                        run.Total = Clips.ValidateWave(reader) / 4;
                    return stream;
                }
                catch { stream.Dispose(); throw; }
            });
        }

        void PlayEditor(bool cut)
        {
            if (selected == null) return;
            var button = cut ? preview : playFull;
            if (playback != null && playback.Control == button) { StopPreview(); return; }
            StopPreview();
            var sources = Included().Select(l => l.Source).ToArray();
            if (sources.Length == 0) return;
            var gain = clipGain;
            int start = cut ? selected.Wave.Start : 0;
            int count = cut ? selected.Wave.End - start : frames;
            var run = new PlaybackRun { Control = button, Description = (string)button.ToolTip, Start = start, Total = count };
            button.Content = "Stop";
            button.ToolTip = "Stop playback";
            AutomationProperties.SetName(button,"Stop playback");
            trackLabel.Foreground = Wave.MarkerColor;
            trackLabel.FontSize = 12;
            trackLabel.FontFamily = new FontFamily("Consolas");
            StartPlayback(run, delegate
            {
                if (!cut) return gain.Listen(TrackMix.Full(sources,count));
                // Apply the same edge fades and gain, in the same order, as export.
                return gain.Listen(new PcmStream(Clips.Selection(TrackMix.Cut(sources,start,count),0,count)));
            });
        }

        async void StartPlayback(PlaybackRun run, Func<Stream> open)
        {
            playback = run;
            var token = run.Cancellation.Token;
            var output = PlaybackOutput;
            bool acquired = false;
            try
            {
                if (output == null) return;
                // Poll the latest completed frame only during playback. Don't
                // enqueue a backlog of stale updates if the UI is busy.
                run.Timer.Tick += delegate { if (run == playback && (Window.IsVisible || offline)) UpdatePlayhead(); };
                run.Timer.Start();
                UpdatePlayhead();
                await playbackSlot.WaitAsync(token);
                acquired = true;
                await Task.Run(delegate
                {
                    using (var stream = open())
                    {
                        token.ThrowIfCancellationRequested();
                        output(stream,run.Total,position => run.Position = position,token);
                    }
                },token);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { if (playback == run && !closing) Toast(e.Message); }
            finally
            {
                if (acquired) playbackSlot.Release();
                if (playback == run) StopPreview();
                run.Cancellation.Dispose();
            }
        }
    }
}
