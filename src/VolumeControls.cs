using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        ClipGain clipGain;
        Slider gainSlider;
        Button autoGain, resetGain;
        bool analyzing;
        int editRevision;

        static string DecibelLabel(int db)
        {
            return db.ToString("+0;−0;0") + " dB";
        }

        static Slider VolumeSlider()
        {
            return new Slider { Minimum = -ClipGain.MaxDb, Maximum = ClipGain.MaxDb,
                SmallChange=1, LargeChange=3, TickFrequency=1, IsSnapToTickEnabled=true,
                IsMoveToPointEnabled=true, VerticalAlignment=VerticalAlignment.Center, IsEnabled=false };
        }

        StackPanel TrackControls(StackPanel root, Lane lane, int index)
        {
            var group = new StackPanel { Width = 177, VerticalAlignment = VerticalAlignment.Center };
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            lane.Label.MinHeight = lane.Label.Height = 28;
            title.Children.Add(lane.Label);
            title.Children.Add(lane.Solo);
            group.Children.Add(title);

            var volume = new DockPanel { Margin = new Thickness(5,2,8,0) };
            var slider = lane.Fader = VolumeSlider();
            var label = lane.Level = Button(DecibelLabel(0), () => slider.Value = 0, "Quiet");
            label.MinHeight = label.Height = 23;
            label.Width = 51;
            label.FontSize = 12;
            label.FontWeight = FontWeights.SemiBold;
            label.Padding = new Thickness(0);
            label.Margin = new Thickness(3,0,0,0);
            label.ToolTip = "Reset " + lane.Title + " to 0 dB";
            label.IsEnabled = false;
            DockPanel.SetDock(label,Dock.Right);
            volume.Children.Add(label);
            volume.Children.Add(slider);
            slider.ToolTip = lane.Title + " volume. Click the dB value to reset this track.";
            root.RegisterName("TrackGain"+index,slider);
            root.RegisterName("TrackReset"+index,label);
            AutomationProperties.SetName(slider,lane.Title + " volume in decibels");
            AutomationProperties.SetName(label,"Reset " + lane.Title + " volume");
            slider.ValueChanged += delegate
            {
                int db = (int)Math.Round(slider.Value);
                if (lane.Gain.Decibels == db) return;
                lane.Gain.Decibels = db;
                editRevision++;
                label.Content = DecibelLabel(db);
            };
            group.Children.Add(volume);
            return group;
        }

        TextBlock SliderReadout()
        {
            var value = Text("",true);
            value.Width = 71;
            value.FontWeight = FontWeights.SemiBold;
            value.Foreground = Color("Accent");
            value.TextAlignment = TextAlignment.Center;
            DockPanel.SetDock(value,Dock.Right);
            return value;
        }

        void BuildVolume(StackPanel root, StackPanel panel)
        {
            clipGain = new ClipGain();
            analyzing = false;
            var controls = new DockPanel { Margin = new Thickness(0,0,0,15) };
            var label = Text(lanes.Length > 1 ? "Master" : "Volume",true);
            label.Width = 61;
            controls.Children.Add(label);

            resetGain = Button("Reset",() => gainSlider.Value = 0);
            autoGain = Button("Auto",BoostSelection);
            resetGain.ToolTip = "Reset overall volume to 0 dB and keep track levels";
            autoGain.ToolTip = "Boost the selected mix toward −1 dB peak, up to +24 dB";
            root.RegisterName("ResetGain",resetGain);
            root.RegisterName("AutoGain",autoGain);
            AutomationProperties.SetName(autoGain,"Automatically boost the selection");
            AutomationProperties.SetName(resetGain,"Reset clip volume");
            foreach (var button in new[] { resetGain,autoGain })
            {
                button.Width = 65;
                button.FontSize = 13;
                button.Padding = new Thickness(3,4,3,4);
                button.Margin = new Thickness(7,0,0,0);
                button.IsEnabled = false;
                DockPanel.SetDock(button,Dock.Right);
                controls.Children.Add(button);
            }

            var value = SliderReadout();
            value.Text = "0 dB";
            controls.Children.Add(value);
            gainSlider = VolumeSlider();
            gainSlider.ToolTip = "Adjust the entire mix for Play, Preview and the exported MP3.";
            root.RegisterName("ClipGain",gainSlider);
            AutomationProperties.SetName(gainSlider,"Clip volume in decibels");
            gainSlider.ValueChanged += delegate
            {
                int db = (int)Math.Round(gainSlider.Value);
                if (clipGain == null || db == clipGain.Decibels) return;
                editRevision++;
                clipGain.Decibels = db;
                value.Text = DecibelLabel(db);
                resetGain.IsEnabled = db != 0;
            };
            controls.Children.Add(gainSlider);
            panel.Children.Add(controls);
        }

        async void BoostSelection()
        {
            if (selected == null || analyzing || !autoGain.IsEnabled || closing || quitAfterWrite) return;
            var gain = clipGain;
            int revision = editRevision;
            var mix = Included();
            var sources = mix.Select(l => l.Source).ToArray();
            var levels = mix.Select(l => l.Gain.Decibels).ToArray();
            int start = selected.Wave.Start, count = selected.Wave.End-start;
            analyzing = true;
            autoGain.IsEnabled = false;
            autoGain.Content = "…";
            try
            {
                int db = await Task.Run(() => ClipGain.Auto(
                    Clips.Selection(TrackMix.Cut(sources,start,count,levels),0,count)));
                // A fast trim, mix change or manual adjustment supersedes Auto.
                if (gain != clipGain || closing || quitAfterWrite || revision != editRevision) return;
                if (db < 0) { Toast("No sound in this selection. Choose a different range or track."); return; }
                gainSlider.Value = db;
                if (db == 0) Toast("The loudest part is already near full volume.");
            }
            catch (Exception e)
            {
                if (gain == clipGain && !closing && revision == editRevision) Toast(e.Message);
            }
            finally
            {
                if (gain == clipGain && !closing)
                {
                    analyzing = false;
                    autoGain.Content = "Auto";
                    autoGain.IsEnabled = lanes.Any(l => l.Included);
                }
            }
        }
    }
}
