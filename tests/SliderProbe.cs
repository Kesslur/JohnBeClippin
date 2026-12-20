// Exercise the actual window resources without displaying a window or using input devices.
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

internal static class SliderProbe
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void Exercise(Window window, double width, double low, double high, double step)
    {
        var panel = new StackPanel();
        window.Content = panel;
        var slider = new Slider { Width = width, Minimum = low, Maximum = high,
            SmallChange = step, IsMoveToPointEnabled = true };
        panel.Children.Add(slider);
        Action layout = delegate
        {
            panel.Measure(new Size(width,80));
            panel.Arrange(new Rect(0,0,width,80));
            panel.UpdateLayout();
        };
        layout();
        Check(slider.Style != null && slider.Style == window.Resources[typeof(Slider)],
            "Slider should inherit the window style");
        var track = slider.Template.FindName("PART_Track",slider) as Track;
        Check(track != null && track.Thumb != null && track.IncreaseRepeatButton != null &&
            track.DecreaseRepeatButton != null, "Missing slider template parts");
        var thumb = track.Thumb;
        double previous = -1;
        for (int i = 0; i <= 4; i++)
        {
            double fraction = i / 4.0;
            slider.Value = low + fraction * (high-low);
            layout();
            double travel = track.ActualWidth - thumb.ActualWidth;
            double left = thumb.TranslatePoint(new Point(),track).X;
            Check(thumb.ActualWidth > 0 && thumb.ActualHeight > 0 && travel > 0 &&
                left >= -1 && left <= travel+1, "Thumb must fit at both ends");
            Check(left > previous && Math.Abs(left - fraction*travel) <= 1,
                "Thumb should move left to right through the entire range");
            var point = new Point(thumb.ActualWidth/2 + (1-fraction)*travel,track.ActualHeight/2);
            double expected = high - fraction*(high-low);
            Check(Math.Abs(track.ValueFromPoint(point) - expected) <= (high-low)/travel,
                "Pointer position should map to the expected value within one pixel");
            previous = left;
        }

        slider.Value = low;
        layout();
        Slider.IncreaseSmall.Execute(null,slider);
        layout();
        Check(Math.Abs(slider.Value - low - step) < 1e-8 && track.Value == slider.Value &&
            slider.IsMoveToPointEnabled && slider.Focusable, "Keyboard step must update the bound track");
        slider.IsEnabled = false;
        Check(!thumb.IsEnabled, "Disabled slider still has an active thumb");
        slider.IsEnabled = true;
        Check(thumb.IsEnabled, "Re-enabled slider must allow dragging");
    }

    static void Picker(Window window)
    {
        var menu = new ContextMenu { Style = (Style)window.Resources["Picker"], MinWidth = 190, MaxHeight = 360 };
        var item = new MenuItem { Header = "Windows default", IsChecked = true };
        menu.Items.Add(item);
        menu.Items.Add(new MenuItem { Header = new TextBlock { Text = "Other source" } });
        menu.Measure(new Size(400,360));
        menu.Arrange(new Rect(0,0,menu.DesiredSize.Width,menu.DesiredSize.Height));
        menu.UpdateLayout();
        Check(item.ActualWidth > 150 && item.ActualHeight >= 28,"Menu row has no hit target");
        var mark = item.Template.FindName("check",item) as TextBlock;
        Check(mark != null && mark.Opacity == 1 && item.Foreground == window.Resources["Accent"],"Show selected item");
        item.IsChecked = false;
        Check(mark.Opacity == 0 && item.Foreground == window.Resources["Ink"],"Clear previous selection");
    }

    [STAThread]
    static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Window window;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(stream);
            Exercise(window,105,-24,24,1);
            Exercise(window,310,-24,24,1);
            Exercise(window,290,0,100,5);
            Exercise(window,370,.1,4.9,.05);
            Picker(window);
            window.Close();
            Console.WriteLine("Slider layouts passed for tracks, master, sound volume and trim length. Dark picker states passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { app.Shutdown(); }
    }
}
