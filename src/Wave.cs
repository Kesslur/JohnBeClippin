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

        // Cache the live waveform colors once. No brush allocation or
        // animation runs on the recorder's meter update path.
        static readonly Brush[] LiveColors = LivePalette();

        static Brush[] LivePalette()
        {
            var colors = new Brush[TrackOverview.Bars];
            for (int i = 0; i < colors.Length; i++)
            {
                double t = (double)i / (colors.Length-1);
                colors[i] = ColorOf((byte)(196-84*t), (byte)(148+68*t*t), 255);
            }
            return colors;
        }

        static readonly Brush Purple = ColorOf(179,161,255);
        static readonly Brush Pale = ColorOf(209,194,255);
        static readonly Brush Dim = ColorOf(87,82,117);
        static readonly Brush Dark = ColorOf(55,58,78);
        static readonly Brush Green = ColorOf(96,223,193);
        int[] peaks = new int[TrackOverview.Bars];
        TrackOverview overview;
        int viewOffset;
        readonly int[] last = new int[TrackOverview.Bars];
        readonly int[] read = new int[1];
        double fill, level;
        int frames, originStart, originEnd;
        enum Drag { None, Left, Right, Body }
        Drag drag;
        double anchor, pendingX;
        bool movePending;
        public int Start, End;
        public bool IsSelected;
        public bool HasPeaks { get { return frames > 0; } }
        public Brush Tint = Purple;
        public Action Chosen;
        public Action Edited;
        internal Action<Wave,double,int,bool> Scrolled;
        internal int ViewStart { get; private set; }
        internal int ViewFrames { get; private set; }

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

        public void Load(TrackOverview track, int timeline = 0)
        {
            frames = Math.Max(timeline,track.Frames);
            Start = track.SuggestedStart;
            End = Math.Min(frames, Start + Clips.Limit);
            SetView(track,0,frames);
        }

        internal void Detail(TrackOverview source, int offset, int total, int first, int count)
        {
            frames = total;
            IsSelected = true;
            SetView(source,first,count,offset);
        }

        // Keep edits and playback in sample frames. Only the mapping between
        // the waveform and the mouse changes when the user zooms or pans.
        internal void SetView(TrackOverview source, int first, int count, int offset = 0)
        {
            ViewStart = first;
            ViewFrames = count;
            overview = source;
            viewOffset = offset;
            PrepareEditor();
            if (Playhead >= 0) ShowPosition(Playhead);
        }

        // At the original width the overview uses 119 bars. Widening a lane
        // samples more of the in-memory peak cache without rereading the WAV.
        void SampleView()
        {
            int columns = Math.Max(TrackOverview.Bars,(int)Math.Round(ActualWidth / 3.4));
            // For deep zoom, never render empty gaps between cached peaks.
            int count = Math.Min(columns,Math.Max(1,ViewFrames / TrackOverview.PeakFrames));
            if (peaks.Length != count) peaks = new int[count];
            overview.DetailPeaks(viewOffset + ViewStart,ViewFrames,peaks);
        }

        internal void ReleaseTrack()
        {
            CancelDrag();
            if (IsMouseCaptured) ReleaseMouseCapture();
            overview = null;
            frames = viewOffset = ViewStart = ViewFrames = Start = End = 0;
            ShowPosition(-1);
            if (highlight != null)
            {
                selection.Rect = Rect.Empty;
                leftGrip.Opacity = rightGrip.Opacity = 0;
            }
            if (joins != null) joins.Opacity = 0;
            Array.Clear(peaks,0,peaks.Length);
            InvalidateVisual();
        }

        double FrameAt(double x) { return ViewStart + x * ViewFrames / ActualWidth; }
        double PixelAt(int frame) { return ActualWidth * (frame - ViewStart) / ViewFrames; }
        bool InView(int frame) { return frame >= ViewStart && frame <= ViewStart + ViewFrames; }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            if (Scrolled == null || frames <= 0 || ActualWidth < 1) return;
            e.Handled = true;
            Wheel(e.GetPosition(this).X,e.Delta,(Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        }

        internal void Wheel(double x, int delta, bool pan)
        {
            if (drag != Drag.None || Scrolled == null || ActualWidth < 1 || frames <= 0 || delta == 0) return;
            Scrolled(this,Math.Max(0,Math.Min(1,x / ActualWidth)),delta,pan);
        }

        // Retain the bright waveform behind a moving clip. A drag changes
        // three coordinates per track, without rebuilding any peak drawings.
        readonly VisualCollection visuals;
        DrawingVisual highlight, joins, leftGrip, rightGrip;
        RectangleGeometry selection;

        void PrepareEditor()
        {
            if (highlight == null)
            {
                selection = new RectangleGeometry();
                visuals.Add(highlight = new DrawingVisual { Clip = selection });
                visuals.Add(leftGrip = new DrawingVisual());
                visuals.Add(rightGrip = new DrawingVisual());
                Unloaded += delegate { CancelDrag(); };
                Cursor = Cursors.Hand;
            }
            // Keep splices above the highlighted audio and behind both grips.
            // A moving selection or playhead never has to redraw them.
            if (overview.Joins.Length != 0 && joins == null)
            {
                joins = new DrawingVisual();
                visuals.Insert(1,joins);
            }
            if (joins != null) joins.Opacity = overview.Joins.Length == 0 ? 0 : 1;
            InvalidateVisual();
        }

        internal void SetSelection(int start, int end)
        {
            Start = start;
            End = end;
            double w = ActualWidth, h = ActualHeight;
            if (w < 1 || h < 1 || frames == 0) return;
            double left = Math.Max(0,Math.Min(w,PixelAt(start)));
            double right = Math.Max(0,Math.Min(w,PixelAt(end)));
            selection.Rect = new Rect(left,0,right-left,h);
            leftGrip.Opacity = InView(start) ? 1 : 0;
            rightGrip.Opacity = InView(end) ? 1 : 0;
            leftGrip.Offset = new Vector(Math.Max(2,left),0);
            rightGrip.Offset = new Vector(Math.Min(w-2,right),0);
        }

        public bool IsMeter;

        // A separate visual moves above the cached waveform. The peak bars
        // and selection do not have to be redrawn on each playback tick.
        DrawingVisual marker;
        double markerHeight;
        internal static readonly Brush MarkerColor = ColorOf(255,195,98);
        internal int Playhead { get; private set; }

        public Wave()
        {
            visuals = new VisualCollection(this);
            Playhead = -1;
        }

        protected override int VisualChildrenCount { get { return visuals.Count; } }
        protected override Visual GetVisualChild(int index) { return visuals[index]; }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (Playhead >= 0) ShowPosition(Playhead);
        }

        internal void ShowPosition(int frame)
        {
            Playhead = frame < 0 || frame > frames || frames == 0 ? -1 : frame;
            if (!InView(Playhead) || ActualWidth < 1 || ActualHeight < 1)
            {
                if (marker != null) marker.Opacity = 0;
                return;
            }
            if (marker == null)
            {
                marker = new DrawingVisual();
                visuals.Add(marker);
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
            marker.Offset = new Vector(Math.Max(1,Math.Min(ActualWidth-1,PixelAt(frame))),0);
            marker.Opacity = 1;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 1 || h < 1) return;
            if (IsMeter)
            {
                int n = Math.Max(1, (int)w / 6);
                for (int i = 0; i < n; i++)
                    dc.DrawRoundedRectangle(i < level * n ? Green : Dark, null,
                        new Rect(i*w/n, (h-8)/2, 4, 8), 1.5, 1.5);
                return;
            }
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0,0,w,h));
            if (frames == 0)
            {
                DrawBars(dc,w,h,false);
                return;
            }
            for (int j=1; j<4; j++)
                dc.DrawRectangle(Dark,null,new Rect(Math.Round(w*j/4),0,1,h));

            if (overview != null) SampleView();
            var bars = new DrawingGroup();
            using (var peaksContext = bars.Open()) DrawBars(peaksContext,w,h,true);
            bars.Freeze();
            dc.PushOpacity(IsSelected ? .65 : .36);
            dc.DrawDrawing(bars);
            dc.Pop();
            using (var bright = highlight.RenderOpen())
            {
                bright.PushOpacity(IsSelected ? .25 : .12);
                bright.DrawRectangle(Tint,null,new Rect(0,0,w,h));
                bright.Pop();
                if (!IsSelected) bright.PushOpacity(.52);
                bright.DrawDrawing(bars);
                if (!IsSelected) bright.Pop();
            }
            if (joins != null && joins.Opacity > 0) DrawJoins(w,h);
            DrawGrip(leftGrip,h);
            DrawGrip(rightGrip,h);
            SetSelection(Start,End);
        }

        void DrawJoins(double w, double h)
        {
            using (var dc = joins.RenderOpen())
            {
                dc.PushClip(new RectangleGeometry(new Rect(0,0,w,h)));
                dc.PushOpacity(IsSelected ? .94 : .62);
                var dash = new Pen(Green,1.3) { DashStyle = new DashStyle(new[] { 3.0, 2.4 },0) };
                dash.Freeze();
                double previous = -8;
                foreach (int boundary in overview.Joins)
                {
                    // The fine-trim view has its own origin within the track.
                    int frame = boundary - viewOffset;
                    if (!InView(frame)) continue;
                    double x = PixelAt(frame);
                    if (x - previous < 8) continue;
                    previous = x;
                    dc.PushOpacity(.64);
                    dc.DrawRectangle(Brushes.Black,null,new Rect(x-1.5,0,3,h));
                    dc.Pop();
                    if (h > 6) dc.DrawLine(dash,new Point(x,1),new Point(x,h-5));
                    var notch = new StreamGeometry();
                    using (var path = notch.Open())
                    {
                        path.BeginFigure(new Point(x-4,h),true,true);
                        path.LineTo(new Point(x,h-5),true,false);
                        path.LineTo(new Point(x+4,h),true,false);
                    }
                    notch.Freeze();
                    dc.DrawGeometry(Green,null,notch);
                }
                dc.Pop();
                dc.Pop();
            }
        }

        void DrawGrip(DrawingVisual grip, double h)
        {
            using (var dc = grip.RenderOpen())
            {
                dc.DrawRectangle(IsSelected ? Brushes.White : Tint,null,new Rect(-.75,0,1.5,h));
                if (IsSelected)
                    dc.DrawRoundedRectangle(Brushes.White,null,new Rect(-2.5,h/2-9,5,18),2,2);
            }
        }

        void DrawBars(DrawingContext dc, double w, double h, bool editor)
        {
            double dx = w / peaks.Length;
            double width = editor ? Math.Max(1,dx-.95) : 3;
            for (int i = 0; i < peaks.Length; i++)
            {
                double x = (i+.5)*dx;
                double a = Math.Pow(peaks[i] / 32768.0, .52);
                double height = Math.Max(editor ? 2 : 3, (h-6)*a);
                var color = editor ? Tint : x >= (1.0-fill)*w ? LiveColors[i] : Dim;
                dc.DrawRoundedRectangle(color, null, new Rect(x-width/2,(h-height)*.5,width,height),width/2,width/2);
            }
        }

        bool NearHandle(double position)
        {
            // Always leave the middle of even a narrow selection draggable.
            double radius = 7.0 * ViewFrames / ActualWidth;
            if (position > Start && position < End) radius = Math.Min(radius,(End-Start)*.25);
            return (InView(Start) && Math.Abs(position-Start) <= radius) ||
                   (InView(End) && Math.Abs(position-End) <= radius);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (frames <= 0 || ActualWidth < 1) return;
            if (Chosen != null) Chosen();
            if (CaptureMouse()) BeginDrag(e.GetPosition(this).X);
            e.Handled = true;
        }

        internal void BeginDrag(double x)
        {
            CancelDrag();
            anchor = FrameAt(x);
            originStart = Start;
            originEnd = End;
            if (NearHandle(anchor))
                drag = InView(Start) && (!InView(End) || Math.Abs(anchor - Start) < Math.Abs(anchor - End))
                    ? Drag.Left : Drag.Right;
            else
            {
                drag = Drag.Body;
                if (anchor < Start || anchor > End)
                {
                    anchor = (Start + End) / 2.0;
                    Move(x);
                }
            }
        }

        void Move(double x)
        {
            if (drag == Drag.None || ActualWidth < 1) return;
            // Preserve the grab offset, including on either side of a handle.
            // Clamp the range, not the pointer, so both ends stay reachable.
            double delta = FrameAt(x) - anchor;
            int shift = (int)Math.Round(Math.Max(-frames, Math.Min(frames,delta)));
            int min = Math.Min(History.Rate / 10, frames);
            int start, end;
            if (drag == Drag.Left)
            {
                start = Math.Max(0, Math.Min(originStart + shift, originEnd - min));
                end = Math.Min(originEnd, start + Clips.Limit);
            }
            else if (drag == Drag.Right)
            {
                end = Math.Min(frames, Math.Max(originEnd + shift, originStart + min));
                start = Math.Max(originStart, end - Clips.Limit);
            }
            else
            {
                int len = originEnd - originStart;
                start = Math.Max(0, Math.Min(frames - len, originStart + shift));
                end = start + len;
            }
            if (start == Start && end == End) return;
            Start = start;
            End = end;
            if (Edited != null) Edited();
        }

        // High polling rate mice can deliver many samples per displayed
        // frame. Consume the latest sample once, with no idle render loop.
        internal void QueueDrag(double x)
        {
            if (drag == Drag.None) return;
            pendingX = x;
            if (movePending) return;
            movePending = true;
            CompositionTarget.Rendering += RenderDrag;
        }

        void RenderDrag(object sender, EventArgs e)
        {
            if (!movePending) return;
            CancelPendingMove();
            Move(pendingX);
        }

        void CancelPendingMove()
        {
            if (!movePending) return;
            CompositionTarget.Rendering -= RenderDrag;
            movePending = false;
        }

        internal void CancelDrag()
        {
            CancelPendingMove();
            drag = Drag.None;
        }

        internal void EndDrag(double x)
        {
            CancelPendingMove();
            Move(x);
            drag = Drag.None;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (frames <= 0 || ActualWidth < 1) return;
            double x = e.GetPosition(this).X;
            if (IsMouseCaptured) QueueDrag(x);
            else Cursor = NearHandle(FrameAt(x)) ? Cursors.SizeWE : Cursors.Hand;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            EndDrag(e.GetPosition(this).X);
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            CancelDrag();
            base.OnLostMouseCapture(e);
        }
    }
}
