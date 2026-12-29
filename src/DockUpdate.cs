using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

[assembly: System.Reflection.AssemblyVersion("0.2.1.0")]
namespace CodexDock
{
    internal sealed class DockUpdate
    {
        internal const string Repository = "https://github.com/asadkhalid-softdev/codex-dock";
        internal const string Latest = "https://api.github.com/repos/asadkhalid-softdev/codex-dock/releases/latest";
        internal static readonly Version Current = new Version(typeof(DockUpdate).Assembly.GetName().Version.ToString(3));
        internal Version Version;
        public sealed class Release
        {
            public string tag_name {get;set;}
            public bool prerelease {get;set;}
            public bool draft {get;set;}
            public Asset[] assets {get;set;}
        }
        public sealed class Asset
        {
            public string name {get;set;}
            public string digest {get;set;}
            public int size {get;set;}
        }

        internal static DockUpdate Parse(string json)
        {
            var release = new JavaScriptSerializer().Deserialize<Release>(json);
            Version version;
            if (release == null || release.draft || release.prerelease ||
                !Regex.IsMatch(release.tag_name ?? "", @"\Av\d+\.\d+\.\d+\z") ||
                !Version.TryParse(release.tag_name.Substring(1), out version) || "v"+version != release.tag_name)
                throw new InvalidDataException("Invalid stable version.");
            if (version <= Current) return null;
            foreach (var asset in release.assets ?? new Asset[0])
                if (asset.name == "CodexDockSetup.exe" && asset.size > 0 && asset.size <= 32*1024*1024 &&
                    Regex.IsMatch(asset.digest ?? "", @"\Asha256:[a-f0-9]{64}\z"))
                    return new DockUpdate { Version=version };
            throw new InvalidDataException("Installer metadata unavailable.");
        }

        internal static DockUpdate Check()
        {
            using (var client = new HttpClient(new HttpClientHandler {AllowAutoRedirect=false}))
            {
                client.Timeout = TimeSpan.FromSeconds(15);
                client.MaxResponseContentBufferSize = 1024*1024;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("CodexDock/"+Current);
                return Parse(client.GetStringAsync(Latest).GetAwaiter().GetResult());
            }
        }

    }
}
