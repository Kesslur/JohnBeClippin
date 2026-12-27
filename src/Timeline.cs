using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace JohnBeClippin
{
    // Store the visible interval separately from the selected audio. Keeping
    // fractional frames here avoids drift on high-resolution scroll wheels.
    internal sealed class TimelineView
    {
        double first, span;
        internal readonly int Total;
        readonly int minimum;
        internal int Count { get { return (int)Math.Round(span); } }
        internal int First { get { return Math.Min(Total-Count,(int)Math.Round(first)); } }
        internal bool Zoomed { get { return Count < Total; } }
        internal bool CanZoom { get { return Count > minimum; } }
        internal string Scale
        {
            get
            {
                double ratio = Total / span;
                return ratio.ToString(ratio >= 100 ? "0" : "0.##") + "×";
            }
        }

        internal TimelineView(int frames)
        {
            Total = frames;
            minimum = Math.Min(frames,History.Rate/4);
            Reset();
        }

        internal void Reset() { first = 0; span = Total; }

        internal bool Scroll(double fraction, int delta, bool pan)
        {
            int priorFirst = First, priorCount = Count;
            if (pan)
                first -= span * delta / 600.0;
            else
            {
                // Two wheel notches double the magnification. The sample
                // beneath the pointer stays fixed, including on muted lanes.
                double next = Math.Max(minimum,Math.Min(Total,span * Math.Pow(2,-delta/240.0)));
                first += (span-next) * fraction;
                span = next;
            }
            first = Math.Max(0,Math.Min(Total-span,first));
            return priorFirst != First || priorCount != Count;
        }

        internal TimelineView AtJoin(int frames, int join)
        {
            var view = new TimelineView(frames);
            view.span = Math.Min(span,frames);
            view.Center(join,join);
            return view;
        }

        internal void Center(int start, int end)
        {
            first = Math.Max(0,Math.Min(Total-span,(start + end - span)/2));
        }

        internal bool Reveal(int start, int end)
        {
            if (!Zoomed || (end > First && start < First + Count)) return false;
            Center(start,end);
            return true;
        }
    }

    internal sealed partial class Shell
    {
        TimelineView timeline, fineView;
        TextBlock scaleLabel;
        Button zoomIn, zoomOut, zoomFit;

        Button ZoomButton(string caption, string label, string name, Action click)
        {
            var button = Button(caption,click,"Quiet");
            button.MinHeight = button.Height = 28;
            button.MinWidth = 29;
            button.FontSize = caption == "Fit" ? 12 : 16;
            button.Padding = new Thickness(6,0,6,1);
            button.Background = Color("Control");
            button.ToolTip = label;
            button.IsEnabled = false;
            AutomationProperties.SetName(button,label);
            Panel("Editor").RegisterName(name,button);
            return button;
        }

        void BuildZoomTools(StackPanel panel)
        {
            var footer = new DockPanel { Margin = new Thickness(9,10,8,0) };
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(controls,Dock.Right);
            zoomOut = ZoomButton("−","Zoom out","ZoomOut",() => StepZoom(-240));
            zoomIn = ZoomButton("+","Zoom in on selection","ZoomIn",() => StepZoom(240));
            zoomFit = ZoomButton("Fit","Show the full clip and reset fine trim zoom","ZoomFit",FitTimeline);
            zoomFit.Margin = new Thickness(7,0,0,0);
            scaleLabel = Text("1×",true);
            scaleLabel.TextAlignment = TextAlignment.Center;
            scaleLabel.Foreground = Color("Accent");
            scaleLabel.FontWeight = FontWeights.SemiBold;
            scaleLabel.Width = 51;
            controls.Children.Add(zoomOut);
            controls.Children.Add(scaleLabel);
            controls.Children.Add(zoomIn);
            controls.Children.Add(zoomFit);
            footer.Children.Add(controls);
            if (destination == null) footer.Children.Add(EditButtons());
            else footer.Children.Add(Text("Drag the edges to choose the part to add.",true));
            controls.ToolTip = "Scroll to zoom. Hold Shift and scroll to pan.";
            panel.Children.Add(footer);
        }

        void StepZoom(int delta)
        {
            if (selected == null) return;
            var wave = selected.Wave;
            timeline.Scroll(.5,delta,false);
            timeline.Center(wave.Start,wave.End);
            DrawTimeline();
        }

        void ScrollTimeline(Wave wave, double fraction, int delta, bool pan)
        {
            if (selected == null || timeline == null) return;
            if (wave == detail)
            {
                if (fineView.Scroll(fraction,delta,pan)) DrawFineView();
            }
            else if (timeline.Scroll(fraction,delta,pan)) DrawTimeline();
        }

        void FitTimeline()
        {
            if (timeline == null) return;
            if (timeline.Zoomed)
            {
                timeline.Reset();
                DrawTimeline();
            }
            if (fineView.Zoomed)
            {
                fineView.Reset();
                DrawFineView();
            }
        }

        void DrawTimeline()
        {
            foreach (var lane in lanes)
                if (lane.Source != null)
                    lane.Wave.SetView(lane.Source,timeline.First,timeline.Count);
            UpdateRuler();
        }

        void UpdateRuler()
        {
            string format = timeline.Count < 2 * History.Rate ? "0.000" : "0.##";
            rulerStart.Text = (timeline.First/44100.0).ToString(format) + "s";
            rulerQuarter.Text = ((timeline.First + timeline.Count*.25)/44100.0).ToString(format) + "s";
            rulerMid.Text = ((timeline.First + timeline.Count*.5)/44100.0).ToString(format) + "s";
            rulerThreeQuarters.Text = ((timeline.First + timeline.Count*.75)/44100.0).ToString(format) + "s";
            rulerEnd.Text = ((timeline.First + timeline.Count)/44100.0).ToString(format) + "s";
            zoomOut.IsEnabled = timeline.Zoomed;
            zoomIn.IsEnabled = timeline.CanZoom;
            zoomFit.IsEnabled = timeline.Zoomed || fineView.Zoomed;
            scaleLabel.Text = timeline.Scale;
        }

        void DrawFineView()
        {
            detail.Detail(selected.Source,detailStart,DetailFrames,fineView.First,fineView.Count);
            int start = detailStart + fineView.First;
            detailTime.Text = "Fine trim   ·   " + (fineView.Zoomed ? fineView.Scale + "   ·   " : "") +
                String.Format("{0:0.00}s – {1:0.00}s",start/44100.0,(start + fineView.Count)/44100.0) +
                (lanes.Length > 1 ? "   ·   " + selected.Title : "");
            zoomFit.IsEnabled = timeline.Zoomed || fineView.Zoomed;
        }
    }
}
