using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Shell;
using System.Windows.Threading;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MinMaxInfo
        {
            public System.Drawing.Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
        }

        // A borderless HWND normally maximizes past the screen edges. Size the
        // client area to the target monitor's work area, in native pixels.
        IntPtr SizeBounds(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (message != 0x0024) return IntPtr.Zero; // WM_GETMINMAXINFO
            var monitor = System.Windows.Forms.Screen.FromHandle(hwnd);
            var work = monitor.WorkingArea;
            var source = HwndSource.FromHwnd(hwnd);
            if (source == null || source.CompositionTarget == null) return IntPtr.Zero;
            var scale = source.CompositionTarget.TransformToDevice;
            var bounds = (MinMaxInfo)Marshal.PtrToStructure(lp,typeof(MinMaxInfo));
            bounds.MaxPosition = new System.Drawing.Point(work.Left - monitor.Bounds.Left,work.Top - monitor.Bounds.Top);
            bounds.MaxSize = new System.Drawing.Point(work.Width,work.Height);
            bounds.MinTrackSize = new System.Drawing.Point((int)Math.Ceiling(Window.MinWidth*scale.M11),
                (int)Math.Ceiling(Window.MinHeight*scale.M22));
            Marshal.StructureToPtr(bounds,lp,false);
            handled = true;
            return IntPtr.Zero;
        }

        void ConfigureWindow()
        {
            // Keep the custom header, but let Windows handle border drags,
            // double-clicks, dragging out of maximize and keyboard snapping.
            Window.SourceInitialized += delegate
            {
                HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle).AddHook(SizeBounds);
            };
            WindowChrome.SetWindowChrome(Window, new WindowChrome {
                CaptionHeight = 58, ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            });
            WindowChrome.SetIsHitTestVisibleInChrome(Btn("Folder"),true);
            WindowChrome.SetIsHitTestVisibleInChrome((UIElement)Btn("Exit").Parent,true);

            // FirstRun reuses the markup in a separate, smaller dialog.
            Window.MinWidth = 676;
            Window.MinHeight = 500;
            Rect workArea = SystemParameters.WorkArea;
            Window.Width = Math.Min(settings.WindowWidth > 0 ? settings.WindowWidth : Window.Width,workArea.Width);
            Window.Height = Math.Min(settings.WindowHeight > 0 ? settings.WindowHeight : Window.Height,workArea.Height-10);
            Find<System.Windows.Controls.ScrollViewer>("Scroll").SizeChanged += delegate { SizeTracks(); };
            var maximize = Btn("Maximize");
            On("Maximize",delegate
            {
                Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            });

            // Save only settled dimensions. Never persist the off-screen size
            // of a minimized window or replace normal bounds with a maximized size.
            int width = (int)Math.Round(Window.Width), height = (int)Math.Round(Window.Height);
            var save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            Action schedule = delegate { save.Stop(); save.Start(); };
            Action flush = delegate
            {
                if (!save.IsEnabled) return;
                save.Stop();
                try { settings.Save(); }
                catch (Exception e) { settingsError = "Could not save window size. " + e.Message; }
            };
            save.Tick += delegate { flush(); };
            Window.Closing += delegate { flush(); };
            Window.SizeChanged += delegate
            {
                if (!Window.IsVisible || Window.WindowState != WindowState.Normal) return;
                int w = (int)Math.Round(Window.ActualWidth), h = (int)Math.Round(Window.ActualHeight);
                if (w < Window.MinWidth || h < Window.MinHeight || (w == width && h == height)) return;
                settings.WindowWidth = width = w;
                settings.WindowHeight = height = h;
                schedule();
            };
            Action update = delegate
            {
                bool full = Window.WindowState == WindowState.Maximized;
                maximize.Content = full ? "\uE923" : "\uE922";
                maximize.ToolTip = full ? "Restore down" : "Maximize";
                AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
                if (settings.WindowMaximized == full) return;
                settings.WindowMaximized = full;
                schedule();
            };
            Window.StateChanged += delegate
            {
                if (Window.WindowState == WindowState.Minimized) Hide();
                else update();
            };
            if (settings.WindowMaximized) Window.WindowState = WindowState.Maximized;
            update();
        }
    }
}
