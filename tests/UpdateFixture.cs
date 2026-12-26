// Two local builds exercise a real restart. Neither opens the app or the network.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using JohnBeClippin;

[assembly: AssemblyCompany("Kesslur")]
[assembly: AssemblyProduct("JohnBeClippin")]
#if NEXT
[assembly: AssemblyVersion("2.0.0.0")]
#else
[assembly: AssemblyVersion("1.0.0.0")]
#endif

internal static class UpdateFixture
{
    static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static GitHubUpdate Release(byte[] bytes, string tag)
    {
        string digest;
        using (var sha = SHA256.Create())
            digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        string json = "{\"draft\":false,\"prerelease\":false,\"tag_name\":\"" + tag +
            "\",\"assets\":[{\"name\":\"JohnBeClippin.exe\",\"state\":\"uploaded\",\"size\":" + bytes.Length +
            ",\"digest\":\"sha256:" + digest + "\",\"browser_download_url\":" +
            "\"https://github.com/Kesslur/JohnBeClippin/releases/download/" + tag + "/JohnBeClippin.exe\"}]}";
        return GitHubUpdate.Parse(Encoding.UTF8.GetBytes(json),UpdateInstaller.Current);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
#if NEXT
            Check(args.Length == 3 && args[0] == "--after-update" && UpdateInstaller.WaitForPrevious(args),
                  "New process did not wait for its predecessor");
            Check(File.Exists(Path.Combine(Home,"old-ready")), "Previous process did not complete the handoff");
            File.WriteAllText(Path.Combine(Home,"new-ready"),UpdateInstaller.Current.ToString());
#else
            Check(args.Length == 1 && args[0] == "--fixture", "Use TestUpdateInstall.ps1");
            string path = Assembly.GetExecutingAssembly().Location;
            byte[] original = File.ReadAllBytes(path);
            byte[] incoming = File.ReadAllBytes(Path.Combine(Home,"next","JohnBeClippin.exe"));
            var release = Release(incoming,"v2.0.0");

            try
            {
                UpdateInstaller.Replace(path,Release(incoming,"v3.0.0"),incoming,
                    p => { throw new Exception("Launched mismatched version"); });
                throw new Exception("Accepted mismatched version");
            }
            catch (InvalidDataException) { }

            var failure = new IOException("Simulated launch failure");
            try
            {
                UpdateInstaller.Replace(path,release,incoming,p =>
                {
                    Check(File.ReadAllBytes(p).SequenceEqual(incoming),"Replacement not installed");
                    throw failure;
                });
                throw new Exception("Missing launch failure");
            }
            catch (IOException e)
            {
                if (e != failure)
                    throw new IOException(File.Exists(path + ".v1.0.0.bak") ? "Rollback failed" : "Initial replacement failed",e);
            }
            Check(File.ReadAllBytes(path).SequenceEqual(original),"Failed launch did not restore the original");
            Check(Directory.GetFiles(Home).Length == 1,"Failed update left staging files");

            try { UpdateInstaller.Install(release,incoming); }
            catch (Exception e) { throw new Exception("Actual install failed",e); }
            Check(File.ReadAllBytes(path + ".v1.0.0.bak").SequenceEqual(original),"Wrong backup");
            Check(File.ReadAllBytes(path).SequenceEqual(incoming),"Wrong installed bytes");
            File.WriteAllText(Path.Combine(Home,"old-ready"),UpdateInstaller.Current.ToString());
#endif
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(Home,"failure.txt"),e.ToString());
            return 1;
        }
    }
}
