using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JohnBeClippin;

internal static class FirstRunProbe
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Snap(Window window, string output)
    {
        var ui = (FrameworkElement)window.Content;
        ui.Measure(new Size(window.Width, Double.PositiveInfinity));
        int height = (int)Math.Ceiling(ui.DesiredSize.Height);
        ui.Arrange(new Rect(0, 0, window.Width, height));
        ui.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)window.Width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(ui);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(output)) encoder.Save(stream);
    }

    [STAThread]
    static int Main()
    {
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string root = Path.Combine(home, "FirstRunTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Directory.CreateDirectory(root);
            string music = Path.Combine(root, "Music");
            var settings = Settings.Load(root, music);
            string proposed = settings.Folder;
            Check(settings.NeedsFolder && !File.Exists(settings.StoragePath), "A new profile needs a folder choice.");
            var window = FirstRun.CreateWindow(settings);
            var body = (StackPanel)((ScrollViewer)window.FindName("Scroll")).Content;
            var shown = (TextBlock)body.FindName("Destination");
            Check(shown.Text == proposed, "Show the suggested folder.");
            shown.Text = @"C:\Users\Alex\Music\JohnBeClippin";
            Snap(window, Path.Combine(home, "first-run.png"));
            var title = (TextBlock)window.FindName("AppName");
            var version = (TextBlock)window.FindName("AppVersion");
            var header = (Grid)window.FindName("Header");
            var exit = (Button)window.FindName("Exit");
            Check(((Button)window.FindName("Folder")).Visibility == Visibility.Collapsed &&
                Math.Abs(title.TranslatePoint(new Point(title.ActualWidth/2,0),header).X - header.ActualWidth/2) <= 1 &&
                version.TranslatePoint(new Point(version.ActualWidth,0),header).X < exit.TranslatePoint(new Point(),header).X,
                "First launch centers the title and keeps folder access and exit separate");

            string blocked = Path.Combine(root, "file");
            File.WriteAllText(blocked, "untouched");
            shown.Text = blocked;
            ((Button)body.FindName("Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((TextBlock)body.FindName("Problem")).Visibility == Visibility.Visible &&
                  File.ReadAllText(blocked) == "untouched", "An unusable path shows an error and preserves the file.");
            window.Close();
            Check(!File.Exists(settings.StoragePath) && !Directory.Exists(proposed) && Settings.Load(root, music).NeedsFolder,
                  "Closing without confirmation leaves setup pending.");

            string selected = Path.Combine(root, "My clips");
            string storage = settings.StoragePath;
            settings.StoragePath = Path.Combine(blocked, "Settings.xml");
            bool failed = false;
            try { FirstRun.SaveFolder(settings, selected); }
            catch (IOException) { failed = true; }
            Check(failed && settings.NeedsFolder && settings.Folder == proposed, "Settings failure rolls back the choice.");
            settings.StoragePath = storage;
            // Exercise the modal result and handoff to the real main window.
            // Keep both test windows invisible and never start audio or startup registration.
            var setup = FirstRun.CreateWindow(settings);
            setup.Opacity = 0;
            setup.ShowInTaskbar = setup.ShowActivated = false;
            var panel = (StackPanel)((ScrollViewer)setup.FindName("Scroll")).Content;
            ((TextBlock)panel.FindName("Destination")).Text = selected;
            setup.ContentRendered += delegate {
                ((Button)panel.FindName("Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (setup.IsVisible) setup.Close();
            };
            Check(setup.ShowDialog() == true, "Accept returns a successful modal result.");
            var next = Settings.Load(root, music);
            Check(!settings.NeedsFolder && !next.NeedsFolder && next.Folder == selected,
                  "The confirmed folder survives restart without a new prompt.");
            Check(Directory.GetFileSystemEntries(selected).Length == 0, "The write probe leaves no files.");
            FirstRun.SaveFolder(next, proposed);
            Check(Directory.Exists(proposed) && Settings.Load(root, music).Folder == proposed,
                  "The suggested folder can be created and selected later.");
            var legacySounds = new[] { "Chime","Pop","Click","Off" };
            var migrated = new[] { "Prism","Arcade","Shutter","Off" };
            for (int i=0; i<legacySounds.Length; ++i)
            {
                next.SaveSound = legacySounds[i];
                next.SoundVolume = 94;
                next.Save();
                var loaded = Settings.Load(root,music);
                Check(loaded.SaveSound == migrated[i] && loaded.SoundVolume == 94,"Migrate saved sound preset");
            }
            var shell = new Shell(next, true);
            app.MainWindow = shell.Window;
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            shell.Window.Opacity = 0;
            shell.Window.ShowInTaskbar = shell.Window.ShowActivated = false;
            bool ready = false;
            shell.Window.ContentRendered += delegate { ready = true; shell.Window.Close(); };
            Check(app.Run(shell.Window) == 0 && ready, "The recorder can open after setup closes.");
            Console.WriteLine("First launch, folder validation, cancellation, rollback and persistence passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && Path.GetDirectoryName(root) == home.TrimEnd('\\') &&
                Path.GetFileName(root).StartsWith("FirstRunTest-", StringComparison.Ordinal))
                Directory.Delete(root, true);
        }
    }
}
