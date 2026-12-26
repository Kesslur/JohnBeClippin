using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace JohnBeClippin
{
    internal static class UpdateInstaller
    {
        const string ReadyPrefix = @"Local\JohnBeClippin.Update.";

        // The backup is still the running image. ReplaceFile requires write
        // access to its source, but a same-directory rename does not.
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool MoveFileEx(string source, string destination, int flags);

        internal static Version Current { get { return typeof(UpdateInstaller).Assembly.GetName().Version; } }

        // Replace only our own portable executable. The command line is never
        // used to select files, a download URL, or a command to execute.
        internal static void Install(GitHubUpdate update, byte[] bytes)
        {
            Replace(typeof(UpdateInstaller).Assembly.Location, update, bytes, Restart);
        }

        internal static void Replace(string path, GitHubUpdate update, byte[] bytes, Action<string> launch)
        {
            update.Verify(bytes);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Open the executable directly to update.");
            var original = AssemblyName.GetAssemblyName(path);
            if (original.Name != "JohnBeClippin" || original.Version >= update.Version)
                throw new InvalidDataException("The installed version changed.");

            // Stage on the same volume. Never overwrite another backup.
            string temp = Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N") + ".tmp");
            string backup = path + ".v" + original.Version.ToString(3) + ".bak";
            if (File.Exists(backup)) backup += "." + Guid.NewGuid().ToString("N");
            bool staged = false;
            try
            {
                using (var file = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    staged = true;
                    file.Write(bytes,0,bytes.Length);
                    file.Flush(true);
                }
                var incoming = AssemblyName.GetAssemblyName(temp);
                var info = FileVersionInfo.GetVersionInfo(temp);
                if (incoming.Name != original.Name || incoming.Version.ToString(3) != update.Version.ToString(3) ||
                    incoming.Version.Revision != 0 || info.CompanyName != "Kesslur" || info.ProductName != "JohnBeClippin")
                    throw new InvalidDataException("Unexpected application or file version.");

                File.Replace(temp,path,backup);
                staged = false;
                try
                {
                    // Keep the verified file read-locked until its process acknowledges startup.
                    using (var locked = File.OpenRead(path))
                    {
                        if (locked.Length != bytes.Length) throw new InvalidDataException("File changed.");
                        update.Verify(File.ReadAllBytes(path));
                        launch(path);
                    }
                }
                catch
                {
                    const int ReplaceExisting = 1;
                    if (!MoveFileEx(backup,path,ReplaceExisting))
                        throw new IOException("Could not restore the backup at " + backup,
                            new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
                    throw;
                }
            }
            finally
            {
                if (staged) File.Delete(temp);
            }
        }

        static void Restart(string path)
        {
            string token = Guid.NewGuid().ToString("N");
            using (var ready = new EventWaitHandle(false,EventResetMode.AutoReset,ReadyPrefix + token))
            using (var parent = Process.GetCurrentProcess())
            using (var next = Process.Start(new ProcessStartInfo {
                FileName = path, WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true,
                Arguments = "--after-update " + parent.Id + " " + token
            }))
            {
                if (next == null || !ready.WaitOne(15000) || next.HasExited)
                    throw new IOException("The new version could not start.");
            }
        }

        // Signal readiness before the old window closes. Wait for hotkeys,
        // capture handles and the single-instance event to be released.
        internal static bool WaitForPrevious(string[] args)
        {
            int id;
            Guid token;
            if (args.Length != 3 || !Int32.TryParse(args[1],out id) || id <= 0 ||
                !Guid.TryParseExact(args[2],"N",out token)) return false;
            try
            {
                using (var parent = Process.GetProcessById(id))
                using (var ready = EventWaitHandle.OpenExisting(ReadyPrefix + token.ToString("N")))
                {
                    if (parent.HasExited) return false;
                    ready.Set();
                    return parent.WaitForExit(60000);
                }
            }
            catch (ArgumentException) { return false; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
        }
    }
}
