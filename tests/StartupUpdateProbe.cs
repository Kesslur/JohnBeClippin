using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JohnBeClippin;

// Offline only. No recording, network request, download or installation.
internal static class StartupUpdateProbe
{
    const string Feed = "{\"tag_name\":\"v1.9.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{" +
        "\"name\":\"JohnBeClippin.exe\",\"state\":\"uploaded\",\"size\":3," +
        "\"digest\":\"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad\"," +
        "\"browser_download_url\":\"https://github.com/Kesslur/JohnBeClippin/releases/download/v1.9.0/JohnBeClippin.exe\"}]}";

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Click(Window window, string name)
    {
        ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void Silent(Window window)
    {
        Check(((Border)window.FindName("UpdatePrompt")).Visibility == Visibility.Collapsed,
            "Unexpected startup update prompt");
        Check(((Border)window.FindName("Notice")).Visibility != Visibility.Visible,
            "Unexpected startup notice");
    }

    static void Snap(Window window, string file, int width = 676, int height = 820)
    {
        var ui = (FrameworkElement)window.Content;
        ui.Measure(new Size(width,height));
        ui.Arrange(new Rect(0,0,width,height));
        ui.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(ui);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var f = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file+".png"))) encoder.Save(f);
    }

    static async Task Probe(string root)
    {
        var feed = Encoding.UTF8.GetBytes(Feed);
        var newer = GitHubUpdate.Parse(feed,new Version(1,8,0));
        var options = new Settings { Folder = root, StoragePath = Path.Combine(root,"JohnBeClippin","Settings.xml") };
        Check(options.CheckAtStartup,"Startup checks must default to on");
        var shell = new Shell(options,true);
        var window = shell.Window;
        int calls = 0, downloads = 0;
        shell.DownloadUpdate = delegate { Interlocked.Increment(ref downloads); return null; };
        shell.CheckRelease = delegate { Interlocked.Increment(ref calls); return newer; };
        Silent(window);
        await Task.WhenAll(shell.CheckAtStartup(),shell.CheckAtStartup());
        Check(calls == 1 && ((Border)window.FindName("UpdatePrompt")).Visibility == Visibility.Visible,
            "One release lookup and one visible prompt expected");
        Check(((TextBlock)window.FindName("UpdateTitle")).Text.Contains("v1.9.0") &&
              ((Button)window.FindName("InstallUpdate")).IsEnabled,"Missing version or disabled install action");
        Snap(window,"update");
        Click(window,"UpdateLater");
        Silent(window);
        await shell.CheckAtStartup();
        Check(calls == 1 && downloads == 0 && options.CheckAtStartup,"Later must dismiss for this launch only");
        Silent(window);

        Click(window,"AutoUpdates");
        window.Close();
        var saved = Settings.Load(root,root);
        Check(!saved.CheckAtStartup,"Disabled startup preference was not saved");
        shell = new Shell(saved,true);
        shell.CheckRelease = delegate { Interlocked.Increment(ref calls); return newer; };
        await shell.CheckAtStartup();
        Check(calls == 1,"A disabled check still requested metadata");
        Silent(shell.Window);
        Click(shell.Window,"AutoUpdates");
        shell.Window.Close();
        Check(Settings.Load(root,root).CheckAtStartup,"Re-enabling startup checks did not persist");

        // Accept on the next launch. Do not fetch a different version from the
        // feed between consent and download, even if the button is clicked twice.
        shell = new Shell(Settings.Load(root,root),true);
        shell.CheckRelease = delegate { Interlocked.Increment(ref calls); return newer; };
        GitHubUpdate accepted = null;
        shell.DownloadUpdate = (release,token) =>
        {
            Interlocked.Increment(ref downloads);
            accepted = release;
            throw new WebException("Simulated download error");
        };
        window = shell.Window;
        await shell.CheckAtStartup();
        Check(downloads == 0 && calls == 2,"A download began before accepting");
        Click(window,"InstallUpdate");
        Click(window,"InstallUpdate");
        var check = (Button)window.FindName("CheckUpdates");
        for (int i = 0; i < 200 && (string)check.Content == "Cancel"; i++) await Task.Delay(10);
        Check(downloads == 1 && calls == 2 && accepted == newer,"Must download only the offered release once");
        Check(((Grid)window.FindName("Options")).Visibility == Visibility.Visible &&
              ((TextBlock)window.FindName("UpdateStatus")).Text.Contains("GitHub") && window.IsEnabled &&
              (string)check.Content == "Check for updates","Download failure must allow manual retry");
        Silent(window);
        window.Close();

        foreach (bool offline in new[] { false, true })
        {
            shell = new Shell(new Settings { Folder = root },true);
            calls = 0;
            shell.CheckRelease = delegate
            {
                Interlocked.Increment(ref calls);
                if (offline) throw new WebException("Simulated offline startup");
                return GitHubUpdate.Parse(feed,new Version(1,9,0));
            };
            await shell.CheckAtStartup();
            Check(calls == 1,"Expected a startup check");
            Silent(shell.Window);
            shell.Window.Close();
        }

        foreach (string action in new[] { "Close", "AutoUpdates", "CheckUpdates" })
            await LateResult(root,newer,action);
    }

    // A canceled startup lookup must never interrupt an explicit user action.
    static async Task LateResult(string root, GitHubUpdate newer, string action)
    {
        int count = 0;
        var shell = new Shell(new Settings { Folder = root },true);
        var started = new TaskCompletionSource<bool>();
        bool cancelled = false;
        shell.CheckRelease = delegate(Version current, CancellationToken token)
        {
            if (Interlocked.Increment(ref count) > 1) return null;
            started.SetResult(true);
            cancelled = token.WaitHandle.WaitOne(4000);
            return newer;
        };
        var pending = shell.CheckAtStartup();
        Check(await Task.WhenAny(started.Task,Task.Delay(3000)) == started.Task,"Lookup did not start");
        if (action == "Close") shell.Window.Close();
        else Click(shell.Window,action);
        await pending;
        Check(cancelled,action + " did not cancel the running lookup");
        if (action == "CheckUpdates")
        {
            var button = (Button)shell.Window.FindName("CheckUpdates");
            for (int i = 0; i < 200 && (string)button.Content == "Cancel"; i++) await Task.Delay(10);
            Check(count == 2 && ((TextBlock)shell.Window.FindName("UpdateStatus")).Text.Contains("up to date"),
                "Startup result interfered with the manual check");
        }
        Silent(shell.Window);
        if (action != "Close") shell.Window.Close();
    }

    [STAThread]
    static int Main()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"StartupUpdate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.BeginInvoke(new Action(async delegate
        {
            try
            {
                await Probe(root);
                Console.WriteLine("Startup prompt, consent, saved preference, silent checks and cancellation races passed.");
                app.Shutdown(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        }));
        try { return app.Run(); }
        finally
        {
            string folder = Path.Combine(root,"JohnBeClippin");
            if (Directory.Exists(folder))
            {
                File.Delete(Path.Combine(folder,"Settings.xml"));
                Directory.Delete(folder);
            }
            Directory.Delete(root);
        }
    }
}
