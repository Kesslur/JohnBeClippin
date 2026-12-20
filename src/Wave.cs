using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;

namespace JohnClipper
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
        static readonly Brush Selection = ColorOf(56,46,84);
        readonly int[] peaks = new int[119];
        readonly int[] last = new int[119];
        readonly int[] read = new int[1];
        double fill, level;
        int frames, anchor, originStart, originEnd, drag;
        public int Start, End;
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

        public void Load(short[] data)
        {
            Array.Clear(peaks, 0, peaks.Length);
            frames = data.Length / 2;
            for (int i = 0; i < data.Length; i++)
            {
                int k = (int)((long)i * peaks.Length / data.Length);
                peaks[k] = Math.Max(peaks[k], Math.Abs((int)data[i]));
            }
            Start = Clips.AutoStart(data);
            End = Math.Min(frames, Start + Clips.Limit);
            Cursor = Cursors.Hand;
            InvalidateVisual();
        }

        public bool IsMeter;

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
                dc.DrawRoundedRectangle(Selection,null,new Rect(left,0,right-left,h),5,5);
            double dx = w / peaks.Length;
            for (int i = 0; i < peaks.Length; i++)
            {
                double x = (i+.5)*dx;
                double a = Math.Pow(peaks[i] / 32768.0, .52);
                double height = Math.Max(3, (h-8)*a);
                var color = x >= left && x <= right ? (editor ? Pale : Purple) : Dim;
                dc.DrawRoundedRectangle(color, null, new Rect(x-1.5,(h-height)*.5,3,height),1.5,1.5);
            }
            if (editor)
                foreach (var x in new[] { Math.Max(2,left), Math.Min(w-2,right) })
                {
                    dc.DrawRoundedRectangle(Purple, null, new Rect(x-1,0,2,h),1,1);
                    dc.DrawRoundedRectangle(Pale,null,new Rect(x-3,h/2-13,6,26),3,3);
                }
        }

        int Position(MouseEventArgs e)
        {
            return Math.Max(0, Math.Min(frames, (int)(frames * e.GetPosition(this).X / ActualWidth)));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (frames <= 0) return;
            CaptureMouse();
            anchor = Position(e);
            originStart = Start;
            originEnd = End;
            double hit = 9 * frames / ActualWidth;
            if (Math.Min(Math.Abs(anchor - Start), Math.Abs(anchor - End)) <= hit)
                drag = Math.Abs(anchor - Start) < Math.Abs(anchor - End) ? 1 : 2;
            else
            {
                drag = 3;
                if (anchor < Start || anchor > End)
                    anchor = (Start + End) / 2;
            }
            Move(Position(e));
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
            if (IsMouseCaptured) Move(pos);
            else Cursor = Math.Min(Math.Abs(pos - Start), Math.Abs(pos - End)) * ActualWidth / frames <= 9 ?
                Cursors.SizeWE : Cursors.Hand;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
        }
    }
}
