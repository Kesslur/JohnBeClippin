using System;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("JohnClipper")]
[assembly: AssemblyProduct("JohnClipper")]
[assembly: AssemblyDescription("Audio replay and Discord Soundboard clips")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace JohnClipper
{
    internal static class Program
    {
        [STAThread]
        public static int Main()
        {
            bool first;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\JohnClipper.Show.1", out first))
            {
                if (!first) { show.Set(); return 0; }
                try
                {
                    // A small 2-D level display doesn't need its own GPU context.
                    System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var shell = new Shell(Settings.Load(), false);
                    var hook = ThreadPool.RegisterWaitForSingleObject(show, delegate {
                        if (!app.Dispatcher.HasShutdownStarted)
                            app.Dispatcher.BeginInvoke(new Action(shell.Restore));
                    }, null, Timeout.Infinite, false);
                    try { return app.Run(shell.Window); }
                    finally { hook.Unregister(null); }
                }
                catch (Exception e)
                {
                    MessageBox.Show(e.GetBaseException().Message, "JohnClipper", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
            }
        }
    }
}
