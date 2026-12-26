using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace JohnBeClippin
{
    // No credentials, background polling, configurable feeds or release scripts.
    internal sealed class GitHubUpdate
    {
        const string Repository = "Kesslur/JohnBeClippin";
        const string Feed = "https://api.github.com/repos/" + Repository + "/releases/latest";
        const string FileName = "JohnBeClippin.exe";
        const int MaxBytes = 16 * 1024 * 1024;

        [DataContract]
        sealed class Release
        {
            [DataMember(Name="draft",IsRequired=true)] public bool Draft { get; set; }
            [DataMember(Name="prerelease",IsRequired=true)] public bool Preview { get; set; }
            [DataMember(Name="tag_name")] public string Tag { get; set; }
            [DataMember(Name="body")] public string Body { get; set; }
            [DataMember(Name="assets")] public Asset[] Assets { get; set; }
        }

        [DataContract]
        sealed class Asset
        {
            [DataMember(Name="name")] public string Name { get; set; }
            [DataMember(Name="browser_download_url")] public string Url { get; set; }
            [DataMember(Name="state")] public string State { get; set; }
            [DataMember(Name="size")] public int Size { get; set; }
            [DataMember(Name="digest")] public string Digest { get; set; }
        }

        readonly Asset asset;
        internal readonly Version Version;
        internal readonly string Notes;
        internal string ReleasePage { get { return "https://github.com/" + Repository + "/releases/tag/v" + Version; } }

        GitHubUpdate(Version version, Asset file, string body)
        {
            Version = version;
            asset = file;
            Notes = FormatNotes(body);
        }

        // Treat release Markdown as text only. A divider separates the user-facing
        // changes from packaging details and checksums on the full release page.
        static string FormatNotes(string body)
        {
            const int limit = 4096;
            var notes = new StringBuilder();
            using (var reader = new StringReader(body ?? ""))
            {
                string line;
                while (notes.Length <= limit && (line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line == "---" && notes.Length > 0) break;
                    if (line.Length == 0 || line == "---") continue;
                    if (notes.Length > 0) notes.Append('\n');
                    notes.Append(line,0,Math.Min(line.Length,limit + 1 - notes.Length));
                }
            }
            if (notes.Length > limit)
            {
                notes.Length = char.IsHighSurrogate(notes[limit-1]) ? limit-1 : limit;
                notes.Append("…");
            }
            string text = notes.ToString().Replace("`","").Replace("**","");
            text = Regex.Replace(text,@"(?m)^#{1,6} +","");
            text = Regex.Replace(text,@"(?m)^[-*+] +","•  ");
            text = Regex.Replace(text,@"!?\[([^\]\n]{1,256})\]\([^\)\n]*\)","$1");
            text = Regex.Replace(text,@"[\p{Cc}-[\n]]|[\u202a-\u202e\u2066-\u2069]"," ").Trim();
            return text.Length > 0 ? text : "No release notes were provided for this version.";
        }

        internal static GitHubUpdate Latest(Version current, CancellationToken cancel)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            return Parse(Get(new Uri(Feed),512*1024,false,cancel),current);
        }

        internal static GitHubUpdate Parse(byte[] json, Version current)
        {
            Release release;
            try
            {
                using (var input = new MemoryStream(json))
                    release = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(input);
            }
            catch (SerializationException e) { throw new InvalidDataException("Invalid GitHub release.",e); }
            Version next;
            if (release == null || release.Draft || release.Preview || String.IsNullOrEmpty(release.Tag) ||
                !Version.TryParse(release.Tag.Substring(1),out next) || next.Build < 0 || next.Revision != -1 ||
                release.Tag != "v" + next.ToString(3))
                throw new InvalidDataException("Expected a stable GitHub release.");
            if (next <= current) return null;

            var files = (release.Assets ?? new Asset[0]).Where(a => a != null && a.Name == FileName).ToArray();
            string expected = "https://github.com/" + Repository + "/releases/download/" + release.Tag + "/" + FileName;
            if (files.Length != 1 || files[0].Url != expected || files[0].State != "uploaded" ||
                files[0].Size <= 0 || files[0].Size > MaxBytes || files[0].Digest == null ||
                files[0].Digest.Length != 71 || !files[0].Digest.StartsWith("sha256:",StringComparison.Ordinal) ||
                !files[0].Digest.Skip(7).All(Uri.IsHexDigit))
                throw new InvalidDataException("Missing or invalid Windows release file.");
            return new GitHubUpdate(next,files[0],release.Body);
        }

        internal byte[] Download(CancellationToken cancel)
        {
            byte[] data = Get(new Uri(asset.Url),asset.Size,true,cancel);
            Verify(data);
            return data;
        }

        internal void Verify(byte[] data)
        {
            if (data.Length == asset.Size)
            {
                using (var sha = SHA256.Create())
                    if (String.Equals("sha256:" + BitConverter.ToString(sha.ComputeHash(data)).Replace("-",""),
                        asset.Digest,StringComparison.OrdinalIgnoreCase)) return;
            }
            throw new InvalidDataException("The update did not match the GitHub release.");
        }

        static byte[] Get(Uri url, int limit, bool assetRequest, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "JohnBeClippin-Updater";
            request.Accept = url.Host == "api.github.com" ? "application/vnd.github+json" : "application/octet-stream";
            request.Timeout = request.ReadWriteTimeout = 15000;
            request.AllowAutoRedirect = false;
            using (cancel.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (assetRequest && response.StatusCode == HttpStatusCode.Found)
                {
                    Uri target;
                    if (!Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out target) ||
                        target.Scheme != "https" || !target.IsDefaultPort || target.UserInfo.Length != 0 ||
                        (target.Host != "release-assets.githubusercontent.com" && target.Host != "objects.githubusercontent.com"))
                        throw new InvalidDataException("Unexpected release download location.");
                    return Get(target,limit,false,cancel);
                }
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
                    throw new InvalidDataException("Unexpected GitHub response.");
                using (var input = response.GetResponseStream())
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[16384];
                    int read;
                    while ((read = input.Read(buffer,0,buffer.Length)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (output.Length+read > limit) throw new InvalidDataException("Oversized download.");
                        output.Write(buffer,0,read);
                    }
                    return output.ToArray();
                }
            }
        }
    }
}
