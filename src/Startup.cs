using Microsoft.Win32;
using System;
using System.IO;
using System.Reflection;

namespace JohnBeClippin
{
    // The visible Settings switch controls one per-user Windows startup entry.
    internal static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Entry = "JohnBeClippin";

        internal static string Command(string executable)
        {
            string command = "\"" + Path.GetFullPath(executable) + "\" --background";
            if (command.Length > 260)
                throw new IOException("Move the app to a shorter path to start it with Windows.");
            return command;
        }

        public static void SetEnabled(bool enabled)
        {
            using (var run = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (run == null) throw new IOException("Windows startup settings are unavailable.");
                if (!enabled) { run.DeleteValue(Entry,false); return; }
                string command = Command(Assembly.GetExecutingAssembly().Location);
                if (!String.Equals(command,run.GetValue(Entry) as string,StringComparison.OrdinalIgnoreCase))
                    run.SetValue(Entry,command,RegistryValueKind.String);
                if (!String.Equals(command,run.GetValue(Entry) as string,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Windows did not save the startup entry.");
            }
        }
    }
}
