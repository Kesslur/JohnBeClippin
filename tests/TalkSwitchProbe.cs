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

    // Exercise the same gate as the capture worker with generated RAWMOUSE
    // flags. Simulate Discord consuming a side button before polling sees it.
    static void MouseButtons(string root)
    {
        const int middleDown = 0x10, middleUp = 0x20, backDown = 0x40, backUp = 0x80,
            forwardDown = 0x100, forwardUp = 0x200;
        var first = new IntPtr(101);
        var second = new IntPtr(202);
        var config = new Settings { Folder = root, Mode = 2, TalkKey = 86 };
        var shell = new Shell(config,true);
        var mouse = shell.mouseTalk;
        Func<bool> held = () => shell.TalkHeld(k => false);
        shell.SetDetectedDiscord(DiscordShortcut.Parse(new[] { "mouse3" }));
        mouse.Apply(first,forwardDown | middleDown);
        Check(!held(),"Unassigned mouse buttons must not activate Mouse 4");
        mouse.Apply(first,forwardUp | middleUp);
        mouse.Apply(first,backDown);
        Check(held(),"Discord Mouse 4 opens even when Windows key polling returns false");
        mouse.Apply(first,0);
        Check(held(),"Mouse motion leaves the button held");
        mouse.Apply(first,backUp);
        Check(!held() && shell.TalkHeld(k => k == 86) && shell.TalkHeld(k => k == 5),
            "Mouse release closes the gate and keyboard and polling fallbacks still work");

        mouse.Apply(first,backDown);
        mouse.Apply(second,backDown);
        mouse.Remove(first);
        Check(held(),"Removing one mouse preserves another held button");
        mouse.Remove(second);
        Check(!held(),"Unplugging a held mouse cannot leave the mic open");
        mouse.Apply(first,backDown);
        mouse.Reset();
        Check(!held(),"Reset clears raw button state");

        mouse.Apply(first,backDown);
        Click(shell,"ToggleDiscord");
        Check(!held() && shell.TalkHeld(k => k == 86),"Disabling Discord leaves only the game key active");
        mouse.Apply(first,backDown);
        Click(shell,"ToggleDiscord");
        shell.SetDetectedDiscord(5);
        Check(!held(),"Re-enabling Auto cannot revive a stale hold");
        mouse.Apply(first,backUp);

        shell.SetDetectedDiscord(DiscordShortcut.Parse(new[] { "left_ctrl", "mouse3" }));
        mouse.Apply(first,backDown);
        Check(!held() && !shell.TalkHeld(k => k == 163) && shell.TalkHeld(k => k == 162) && !held(),
            "A raw Mouse 4 chord requires the correct modifier for the entire hold");
        mouse.Apply(first,backUp);
        Check(!shell.TalkHeld(k => k == 162),"Modifier alone leaves the gate closed");

        Click(shell,"DiscordTalk");
        mouse.Apply(first,forwardDown);
        Check(!held(),"The binding prompt keeps the mic closed");
        shell.Assign(6,true);
        Check(!held() && !held(),"The binding press cannot activate the newly assigned Mouse 5");
        mouse.Apply(first,forwardUp);
        Check(!held(),"Release the binding press");
        mouse.Apply(first,backDown);
        Check(!held(),"Rebinding removes the previous Mouse 4 shortcut");
        mouse.Apply(first,backUp);
        mouse.Apply(first,forwardDown);
        Check(held(),"A fresh Mouse 5 press activates the manual shortcut");
        mouse.Apply(first,forwardUp);
        Check(!held(),"Mouse 5 release closes the gate");

        Click(shell,"Talk");
        shell.Assign(4);
        mouse.Apply(first,middleDown);
        Check(held(),"In-game middle mouse works with polling unavailable");
        mouse.Apply(first,forwardDown | middleUp);
        Check(held(),"Changing held slots in one packet keeps the other slot active");
        Click(shell,"Off");
        Click(shell,"Hold");
        Check(!held(),"Switching mic mode clears the prior raw hold");
        shell.Window.Close();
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
            MouseButtons(root);
            app.Shutdown();
            Console.WriteLine("Discord only, in-game only, disabled, upgrade, restart, fresh Auto and raw mouse holds passed.");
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
