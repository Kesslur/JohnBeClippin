using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;

namespace JohnBeClippin
{
    internal sealed class Wave : FrameworkElement
    {
        static SolidColorBrush ColorOf(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r,g,b));
            brush.Freeze();
            return brush;
        }

        static readonly Brush Purple = ColorOf(182,157,255);
        static readonly Brush Pale = ColorOf(209,194,255);
        static readonly Brush Dim = ColorOf(81,79,103);
        static readonly Brush Dark = ColorOf(56,57,69);
        static readonly Brush Green = ColorOf(109,223,186);
        readonly int[] peaks = new int[TrackOverview.Bars];
        readonly int[] last = new int[TrackOverview.Bars];
        readonly int[] read = new int[1];
        double fill, level;
        int frames, anchor, originStart, originEnd, drag;
        double downX;
        bool chooseOnly;
        public int Start, End;
        public bool IsSelected;
        public bool HasPeaks { get { return frames > 0; } }
        public Brush Tint = Purple;
        public Action Chosen;
        public Action Edited;

        public void Live(Recorder recorder, long now)
        {
            Array.Clear(peaks, 0, peaks.Length);
            int count = recorder.Seconds * History.Rate;
            double filled = recorder.Paused ? 0 : Math.Min(1, (double)(now - recorder.Since) / count);
            if (recorder.Pc != null) recorder.Pc.Buffer.Peaks(now - count, count, peaks);
            if (recorder.Mic != null) recorder.Mic.Buffer.Peaks(now - count, count, peaks);
            bool dirty = filled != fill;
            fill = filled;
            for (int i = 0; i < peaks.Length; i++)
                if (peaks[i] != last[i]) { dirty = true; last[i] = peaks[i]; }
            if (dirty) InvalidateVisual();
        }

        public void Meter(Channel channel, long now)
        {
            read[0] = 0;
            if (channel != null) channel.Buffer.Peaks(now - History.Rate / 5, History.Rate / 5, read);
            double target = read[0] > 3 ? Math.Pow(read[0] / 32768.0, .35) : 0;
            double next = Math.Max(target, level - .18);
            if (level != next) { level = next; InvalidateVisual(); }
        }

        public void Load(TrackOverview track)
        {
            Array.Copy(track.Peaks, peaks, peaks.Length);
            frames = track.Frames;
            Start = track.SuggestedStart;
            End = Math.Min(track.Frames, Start + Clips.Limit);
            Cursor = Cursors.Hand;
            InvalidateVisual();
        }

        internal void Detail(TrackOverview source, int offset, int count)
        {
            source.DetailPeaks(offset,count,peaks);
            frames = count;
            IsSelected = true;
            Cursor = Cursors.Hand;
        }

        public bool IsMeter;

        // A separate visual moves above the cached waveform. The 119 peak bars
        // and selection do not have to be redrawn on each playback tick.
        DrawingVisual marker;
        double markerHeight;
        internal static readonly Brush MarkerColor = ColorOf(255,195,98);
        internal int Playhead { get; private set; }

        public Wave() { Playhead = -1; }

        protected override int VisualChildrenCount { get { return marker == null ? 0 : 1; } }
        protected override Visual GetVisualChild(int index)
        {
            if (index != 0 || marker == null) throw new ArgumentOutOfRangeException("index");
            return marker;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (Playhead >= 0) ShowPosition(Playhead);
        }

        internal void ShowPosition(int frame)
        {
            Playhead = frame < 0 || frame > frames || frames == 0 ? -1 : frame;
            if (Playhead < 0 || ActualWidth < 1 || ActualHeight < 1)
            {
                if (marker != null) marker.Opacity = 0;
                return;
            }
            if (marker == null)
            {
                marker = new DrawingVisual();
                AddVisualChild(marker);
            }
            if (markerHeight != ActualHeight)
            {
                markerHeight = ActualHeight;
                using (var dc = marker.RenderOpen())
                {
                    dc.PushOpacity(.65);
                    dc.DrawRectangle(Brushes.Black,null,new Rect(-2,0,4,markerHeight));
                    dc.Pop();
                    dc.DrawRectangle(MarkerColor,null,new Rect(-1,0,2,markerHeight));
                    var pointer = new StreamGeometry();
                    using (var p = pointer.Open())
                    {
                        p.BeginFigure(new Point(-5,0),true,true);
                        p.LineTo(new Point(5,0),true,false);
                        p.LineTo(new Point(0,6),true,false);
                    }
                    pointer.Freeze();
                    dc.DrawGeometry(MarkerColor,null,pointer);
                }
            }
            marker.Offset = new Vector(Math.Max(1,Math.Min(ActualWidth-1,ActualWidth*frame/frames)),0);
            marker.Opacity = 1;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 1 || h < 1) return;
            if (IsMeter)
            {
                int n = Math.Max(1, (int)w / 5);
                for (int i = 0; i < n; i++)
                    dc.DrawRoundedRectangle(i < level * n ? Green : Dark, null, new Rect(i*w/n, 2, 3, h-4), 1, 1);
                return;
            }
            bool editor = frames > 0;
            double left = editor ? w * Start / frames : (1.0-fill)*w;
            double right = editor ? w * End / frames : w;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0,0,w,h));
            if (editor)
            {
                dc.PushOpacity(IsSelected ? .25 : .12);
                dc.DrawRectangle(Tint,null,new Rect(left,0,right-left,h));
                dc.Pop();
                for (int j=1; j<4; j++)
                    dc.DrawRectangle(Dark,null,new Rect(Math.Round(w*j/4),0,1,h));
            }
            double dx = w / peaks.Length;
            for (int i = 0; i < peaks.Length; i++)
            {
                double x = (i+.5)*dx;
                double a = Math.Pow(peaks[i] / 32768.0, .52);
                double height = Math.Max(editor ? 2 : 3, (h-6)*a);
                bool inside = x >= left && x <= right;
                var color = editor ? Tint : inside ? Purple : Dim;
                double width = editor ? Math.Max(1,dx-.95) : 3;
                if (editor && !inside) dc.PushOpacity(IsSelected ? .67 : .46);
                dc.DrawRoundedRectangle(color, null, new Rect(x-width/2,(h-height)*.5,width,height),width/2,width/2);
                if (editor && !inside) dc.Pop();
            }
            if (editor)
                foreach (var x in new[] { Math.Max(2,left), Math.Min(w-2,right) })
                {
                    dc.DrawRectangle(IsSelected ? Brushes.White : Tint,null,new Rect(x-.75,0,1.5,h));
                    if (IsSelected)
                        dc.DrawRoundedRectangle(Brushes.White,null,new Rect(x-2.5,h/2-9,5,18),2,2);
                }
        }

        int Position(MouseEventArgs e)
        {
            return Math.Max(0, Math.Min(frames, (int)(frames * e.GetPosition(this).X / ActualWidth)));
        }

        bool NearHandle(int position)
        {
            // Always leave the middle of even a narrow selection draggable.
            double radius = 7 * frames / ActualWidth;
            if (position > Start && position < End) radius = Math.Min(radius,(End-Start)*.25);
            return Math.Min(Math.Abs(position-Start),Math.Abs(position-End)) <= radius;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (frames <= 0) return;
            chooseOnly = !IsSelected;
            if (Chosen != null) Chosen();
            CaptureMouse();
            downX = e.GetPosition(this).X;
            anchor = Position(e);
            originStart = Start;
            originEnd = End;
            if (NearHandle(anchor))
                drag = Math.Abs(anchor - Start) < Math.Abs(anchor - End) ? 1 : 2;
            else
            {
                drag = 3;
                if (anchor < Start || anchor > End)
                    anchor = (Start + End) / 2;
            }
            if (!chooseOnly && drag == 3) Move(Position(e));
            e.Handled = true;
        }

        void Move(int pos)
        {
            int min = Math.Min(History.Rate / 10, frames);
            if (drag == 1)
            {
                Start = Math.Min(pos, originEnd - min);
                End = Math.Min(originEnd, Start + Clips.Limit);
            }
            else if (drag == 2)
            {
                End = Math.Max(pos, originStart + min);
                Start = Math.Max(originStart, End - Clips.Limit);
            }
            else
            {
                int len = originEnd - originStart;
                Start = Math.Max(0, Math.Min(frames - len, originStart + pos - anchor));
                End = Start + len;
            }
            InvalidateVisual();
            if (Edited != null) Edited();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (frames <= 0) return;
            int pos = Position(e);
            if (IsMouseCaptured)
            {
                if (chooseOnly && Math.Abs(e.GetPosition(this).X-downX) < SystemParameters.MinimumHorizontalDragDistance) return;
                chooseOnly = false;
                Move(pos);
            }
            else Cursor = NearHandle(pos) ? Cursors.SizeWE : Cursors.Hand;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
        }
    }
}
