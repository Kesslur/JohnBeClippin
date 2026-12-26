// Offline by default. --live verifies the published asset without running it.
using System;
using System.IO;
using System.Text;
using JohnBeClippin;

internal static class ReleaseProbe
{
    const string Asset = "{\"name\":\"JohnBeClippin.exe\",\"state\":\"uploaded\",\"size\":3," +
        "\"digest\":\"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad\"," +
        "\"browser_download_url\":\"https://github.com/Kesslur/JohnBeClippin/releases/download/v1.10.0/JohnBeClippin.exe\"}";
    const string Feed = "{\"tag_name\":\"v1.10.0\",\"draft\":false,\"prerelease\":false,\"assets\":[" + Asset + "]}";
    static readonly Version Installed = new Version(1,9,0);

    static GitHubUpdate Read(string json, Version current = null)
    {
        return GitHubUpdate.Parse(Encoding.UTF8.GetBytes(json),current ?? Installed);
    }

    static void Reject(Action test, string reason)
    {
        try { test(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted " + reason);
    }

    static void Exclude(string json)
    {
        try { if (Read(json) == null) return; }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Offered an unstable or invalid release");
    }

    static int Main(string[] args)
    {
        try
        {
            var release = Read(Feed);
            if (release == null || release.Version != new Version(1,10,0) ||
                Read(Feed,new Version(1,10,0)) != null || Read(Feed,new Version(1,11,0)) != null)
                throw new InvalidOperationException("Only offer strictly newer numeric versions");

            Exclude(Feed.Replace("\"draft\":false","\"draft\":true"));
            Exclude(Feed.Replace("\"prerelease\":false","\"prerelease\":true"));
            Exclude(Feed.Replace("v1.10.0","v1.10.0-beta"));
            Exclude(Feed.Replace("v1.10.0","v1.10"));
            Reject(() => Read(Feed.Replace(Asset,"")),"missing executable");
            Reject(() => Read(Feed.Replace(Asset,Asset + "," + Asset)),"duplicate executable");
            Reject(() => Read(Feed.Replace("uploaded","new")),"unfinished upload");
            Reject(() => Read(Feed.Replace("github.com/","github.com.example.org/")),"untrusted host");
            Reject(() => Read(Feed.Replace("/Kesslur/","/other/")),"different publisher");
            Reject(() => Read(Feed.Replace("download/v1.10.0","download/v1.9.0")),"wrong release URL");
            Reject(() => Read(Feed.Replace("https:","http:")),"non-HTTPS asset");
            Reject(() => Read(Feed.Replace("sha256:","sha1:")),"unexpected digest algorithm");
            Reject(() => Read(Feed.Replace("ba7816bf","zz7816bf")),"invalid hex digest");

            var changes = Read(Feed.Insert(1,"\"body\":\"### Fixes\\r\\n- **Trim** [audio](https://example.org)\\n---\\nSHA-256\","));
            if (changes.Notes != "Fixes\n•  Trim audio" ||
                changes.ReleasePage != "https://github.com/Kesslur/JohnBeClippin/releases/tag/v1.10.0")
                throw new InvalidOperationException("Use readable text and the official page for the offered release");
            if (String.IsNullOrWhiteSpace(release.Notes) || Read(Feed.Insert(1,"\"body\":null,")).Notes != release.Notes ||
                Read(Feed.Insert(1,"\"body\":\"  \\r\\n  \",")).Notes != release.Notes)
                throw new InvalidOperationException("Missing or blank release notes must have a fallback");
            var longText = new string('a',4095) + "\\ud83d\\udce2 more";
            if (Read(Feed.Insert(1,"\"body\":\"" + longText + "\",")).Notes != new string('a',4095) + "…")
                throw new InvalidOperationException("Truncate long notes without splitting a Unicode character");

            var bytes = Encoding.ASCII.GetBytes("abc");
            release.Verify(bytes);
            Reject(() => release.Verify(Encoding.ASCII.GetBytes("abd")),"altered bytes");
            Reject(() => Read(Feed.Replace("\"size\":3","\"size\":4")).Verify(bytes),"wrong declared size");
            Console.WriteLine("Release versions, notes, page URL, asset source, byte count and SHA-256 checks passed.");
            if (Array.IndexOf(args,"--live") >= 0)
            {
                using (var stop = new System.Threading.CancellationTokenSource(35000))
                {
                    var latest = GitHubUpdate.Latest(new Version(0,0,0),stop.Token);
                    Console.WriteLine("Release notes for {0} ({1} characters)",latest.ReleasePage,latest.Notes.Length);
                    var data = latest.Download(stop.Token);
                    Console.WriteLine("Verified v{0} on GitHub, {1} bytes.",latest.Version,data.Length);
                }
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
