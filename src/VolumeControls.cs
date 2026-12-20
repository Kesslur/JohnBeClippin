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

        void BuildVolume(StackPanel root, StackPanel panel)
        {
            clipGain = new ClipGain();
            analyzing = false;
            var controls = new DockPanel { Margin = new Thickness(0,0,0,15) };
            var label = Text("Volume",true);
            label.Width = 61;
            controls.Children.Add(label);

            resetGain = Button("Reset",() => gainSlider.Value = 0);
            autoGain = Button("Auto",BoostSelection);
            resetGain.ToolTip = "Restore original volume (0 dB)";
            autoGain.ToolTip = "Boost the selected mix toward −1 dB peak, up to +24 dB";
            root.RegisterName("ResetGain",resetGain);
            root.RegisterName("AutoGain",autoGain);
            AutomationProperties.SetName(autoGain,"Automatically boost the selection");
            AutomationProperties.SetName(resetGain,"Reset clip volume");
            foreach (var button in new[] { resetGain,autoGain })
            {
                button.Width = 65;
                button.Padding = new Thickness(4,6,4,6);
                button.Margin = new Thickness(8,0,0,0);
                button.IsEnabled = false;
                DockPanel.SetDock(button,Dock.Right);
                controls.Children.Add(button);
            }

            var value = Text("0 dB");
            value.Width = 65;
            value.FontWeight = FontWeights.SemiBold;
            value.Foreground = Color("Accent");
            value.TextAlignment = TextAlignment.Center;
            DockPanel.SetDock(value,Dock.Right);
            controls.Children.Add(value);
            gainSlider = new Slider { Minimum = -ClipGain.MaxDb, Maximum = ClipGain.MaxDb,
                SmallChange=1, LargeChange=3, TickFrequency=1, IsSnapToTickEnabled=true,
                IsMoveToPointEnabled=true, VerticalAlignment=VerticalAlignment.Center,
                IsEnabled=false, ToolTip="Adjust Play, Preview and the exported MP3. The original stays unchanged." };
            root.RegisterName("ClipGain",gainSlider);
            AutomationProperties.SetName(gainSlider,"Clip volume in decibels");
            gainSlider.ValueChanged += delegate
            {
                int db = (int)Math.Round(gainSlider.Value);
                if (clipGain == null || db == clipGain.Decibels) return;
                editRevision++;
                clipGain.Decibels = db;
                value.Text = db.ToString("+0;−0;0") + " dB";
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
            var sources = Included().Select(l => l.Source).ToArray();
            int start = selected.Wave.Start, count = selected.Wave.End-start;
            analyzing = true;
            autoGain.IsEnabled = false;
            autoGain.Content = "…";
            try
            {
                int db = await Task.Run(() => ClipGain.Auto(
                    Clips.Selection(TrackMix.Cut(sources,start,count),0,count)));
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
