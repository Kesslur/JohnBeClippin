using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using JohnBeClippin;

internal static class TalkSwitchProbe
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static Button Find(Shell shell, string id)
    {
        return (Button)shell.Window.FindName(id);
    }

    static void Click(Shell shell, string id)
    {
        var button = Find(shell,id);
        Check(button.IsEnabled,id + " disabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [STAThread]
    static int Main()
    {
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string root = Path.Combine(home,"TalkSwitchTest-" + Guid.NewGuid().ToString("N"));
        string profile = Path.Combine(root,"JohnBeClippin");
        string file = Path.Combine(profile,"Settings.xml");
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Directory.CreateDirectory(profile);
            File.WriteAllText(file,"<Settings><Mode>2</Mode><TalkKey>86</TalkKey><DiscordAuto>false</DiscordAuto>" +
                "<DiscordKey>5</DiscordKey></Settings>");
            var config = Settings.Load(root,root);
            var shell = new Shell(config,true);
            Check(config.GameEnabled && config.DiscordEnabled && shell.TalkHeld(k => k == 86) &&
                shell.TalkHeld(k => k == 5),"Upgrades keep both shortcuts working");
            Click(shell,"ToggleGame");
            Check(!Find(shell,"Talk").IsEnabled && !shell.TalkHeld(k => k == 86) &&
                shell.TalkHeld(k => k == 5),"Discord only");
            Click(shell,"ToggleDiscord");
            Check(!Find(shell,"DiscordTalk").IsEnabled && !Find(shell,"DiscordAuto").IsEnabled,
                "Disabled Discord controls");
            Check(!shell.TalkHeld(k => { throw new Exception("Disabled slot polled a key"); }),
                "No microphone audio when both shortcuts are off");
            Check(((TextBlock)shell.Window.FindName("TalkHint")).Visibility == Visibility.Visible,
                "Explain both shortcuts being off");
            shell.Window.Close();

            var next = Settings.Load(root,root);
            Check(!next.DiscordEnabled && !next.GameEnabled && !next.DiscordAuto &&
                next.TalkKey == 86 && next.DiscordKey == 5, "Keys and disabled states saved independently");
            shell = new Shell(next,true);
            Check(!shell.TalkHeld(k => true),"Disabled after restarting");
            Click(shell,"ToggleGame");
            Check(shell.TalkHeld(k => k == 86) && !shell.TalkHeld(k => k == 5),"In-game only");
            Click(shell,"ToggleDiscord");
            Check(shell.TalkHeld(k => k == 5),"Restore manual Discord shortcut");
            Click(shell,"DiscordAuto");
            shell.SetDetectedDiscord(6);
            Check(shell.TalkHeld(k => k == 6),"Detected Discord shortcut");
            Click(shell,"ToggleDiscord");
            shell.SetDetectedDiscord(4);
            Click(shell,"ToggleDiscord");
            Check(!shell.TalkHeld(k => k == 6 || k == 4),"Wait for fresh Auto detection after enabling");
            shell.SetDetectedDiscord(4);
            Check(shell.TalkHeld(k => k == 4),"Resume Auto");
            Click(shell,"ToggleDiscord");
            Click(shell,"Off");
            Click(shell,"Hold");
            Check(!next.DiscordEnabled && next.DiscordAuto && next.GameEnabled &&
                shell.TalkHeld(k => k == 86) && !shell.TalkHeld(k => k == 4), "Changing mic mode preserves switches");
            shell.Window.Close();
            var saved = Settings.Load(root,root);
            Check(!saved.DiscordEnabled && saved.GameEnabled && saved.DiscordAuto &&
                saved.DiscordKey == 5 && saved.TalkKey == 86, "Manual keys and Auto survive switching");
            app.Shutdown();
            Console.WriteLine("Discord only, in-game only, disabled, upgrade, restart and fresh Auto checks passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(profile)) { File.Delete(file); Directory.Delete(profile); }
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }
}
