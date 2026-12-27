using System;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

[assembly: AssemblyTitle("JohnBeClippin")]
[assembly: AssemblyProduct("JohnBeClippin")]
[assembly: AssemblyDescription("Audio replay and Discord Soundboard clips")]
[assembly: AssemblyCompany("Kesslur")]
[assembly: AssemblyCopyright("Copyright © 2026 Kesslur. Licensed under GPLv3.")]
[assembly: AssemblyVersion("1.8.7.0")]

namespace JohnBeClippin
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool updated = args.Length > 0 && args[0] == "--after-update";
            if (updated && !UpdateInstaller.WaitForPrevious(args)) return 1;
            bool signIn = Array.IndexOf(args, "--background") >= 0;
            bool tray = signIn || Array.IndexOf(args,"--tray") >= 0;
            bool first;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\JohnBeClippin.Show.1", out first))
            {
                if (!first) { if (!tray) show.Set(); return 0; }
                try
                {
                    // A small 2-D level display doesn't need its own GPU context.
                    System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    var options = Settings.Load();
                    if (signIn && !options.StartWithWindows) return 0;
                    if (options.NeedsFolder)
                    {
                        // A stale startup shortcut must not show setup or record at sign-in.
                        if (signIn || !FirstRun.Choose(options)) return 0;
                    }
                    if (!signIn && options.Warning == null)
                    {
                        try { Startup.SetEnabled(options.StartWithWindows); }
                        catch (Exception e) { options.Warning = "Could not configure startup. " + e.Message; }
                    }
                    if (!signIn) Brand.RefreshShellIcon();
                    var shell = new Shell(options, false, updated);
                    app.MainWindow = shell.Window;
                    app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                    var hook = ThreadPool.RegisterWaitForSingleObject(show, delegate {
                        if (!app.Dispatcher.HasShutdownStarted)
                            app.Dispatcher.BeginInvoke(new Action(shell.Restore));
                    }, null, Timeout.Infinite, false);
                    try
                    {
                        if (!tray) return app.Run(shell.Window);
                        // Create the tray, capture streams and WM_HOTKEY target
                        // without showing the window or stealing focus at sign-in.
                        new WindowInteropHelper(shell.Window).EnsureHandle();
                        return app.Run();
                    }
                    finally { hook.Unregister(null); }
                }
                catch (Exception e)
                {
                    MessageBox.Show(e.GetBaseException().Message, "JohnBeClippin", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
            }
        }
    }
}
