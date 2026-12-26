using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class DesktopRelayLaunch
    {
        public int Schema {get;set;}
        public bool QualificationOnly {get;set;}
        public string ProfileId {get;set;}
        public string RuntimeStamp {get;set;}
        public string HelperPath {get;set;}
        public string HelperHash {get;set;}
        public string ReferencePath {get;set;}
        public string ReferenceHash {get;set;}
        public string SnapshotPath {get;set;}
    }

    internal static class DesktopRelayLaunchSettings
    {
        internal static string ConfigurationPath(ProfileStore store,string id)
        {return Path.Combine(store.Root,"research","desktop-relay-next-"+id+".json");}
        private static bool Hash(string value) {return value!=null && Regex.IsMatch(value,"^[0-9a-f]{64}$");}
        private static bool SamePath(string first,string second)
        {return first!=null && Path.IsPathRooted(first) && String.Equals(Path.GetFullPath(first),Path.GetFullPath(second),StringComparison.OrdinalIgnoreCase);}

        internal static bool ValidShape(DesktopRelayLaunch value,bool launched)
        {
            if(value==null || value.Schema!=1 || !value.QualificationOnly || String.IsNullOrEmpty(value.ProfileId) || String.IsNullOrWhiteSpace(value.RuntimeStamp) ||
                !Hash(value.HelperHash) || !Hash(value.ReferenceHash) || String.IsNullOrEmpty(value.HelperPath) || !Path.IsPathRooted(value.HelperPath) ||
                String.IsNullOrEmpty(value.ReferencePath) || !Path.IsPathRooted(value.ReferencePath)) return false;
            return launched ? !String.IsNullOrEmpty(value.SnapshotPath) && Path.IsPathRooted(value.SnapshotPath) : value.SnapshotPath==null;
        }
        internal static void Verify(ProfileStore store,Profile profile,string runtime,DesktopRelayLaunch value,bool launched=true)
        {
            if(!ValidShape(value,launched) || profile.IsDefault || value.ProfileId!=profile.Id || value.RuntimeStamp!=runtime ||
                !SamePath(profile.Root,Path.Combine(store.Root,"feasibility","beta")) ||
                !SamePath(value.HelperPath,Path.Combine(store.Root,"components",value.HelperHash,"HarnessRelay.exe")) ||
                !SamePath(value.ReferencePath,Path.Combine(store.Root,"research","desktop-relay-references",value.ReferenceHash,"reference.json")))
                throw new IOException("The beta relay launch reference is incomplete or from another account/runtime.");
            if(launched)
            {
                var parent=Path.GetDirectoryName(value.SnapshotPath);Guid id;
                if(Path.GetFileName(value.SnapshotPath)!="snapshot.json" || !Guid.TryParseExact(Path.GetFileName(parent),"N",out id) ||
                    !SamePath(Path.GetDirectoryName(parent),Path.Combine(store.Root,"research","desktop-relay-live")))
                    throw new IOException("The native relay observation location changed.");
            }
            if(RuntimeCompatibility.Hash(value.HelperPath)!=value.HelperHash || RuntimeCompatibility.Hash(value.ReferencePath)!=value.ReferenceHash)
                throw new IOException("The immutable relay component/reference changed. Existing ownership is preserved.");
            var file=new FileInfo(value.ReferencePath);
            if(file.Length>1024*1024) throw new IOException("The native bootstrap reference exceeds its supported size.");
            new JavaScriptSerializer {MaxJsonLength=1024*1024}.Deserialize<DesktopRelayBootstrap>(File.ReadAllText(value.ReferencePath)).ValidateHome(AccountIdentity.Home(profile));
        }
        internal static DesktopRelayLaunch Apply(ProfileStore store,Profile profile,string runtime,ProcessStartInfo start)
        {
            // These private qualification controls cannot leak from the process
            // launching Dock into the other account's normal startup.
            foreach(var name in new[]{"CODEX_DOCK_DESKTOP_RELAY_REFERENCE","CODEX_DOCK_DESKTOP_RELAY_SHA256","CODEX_DOCK_DESKTOP_RELAY_SNAPSHOT"}) start.EnvironmentVariables.Remove(name);
            var path=ConfigurationPath(store,profile.Id);
            if(!File.Exists(path)) return null;
            var file=new FileInfo(path);
            if(file.Length>65536) throw new IOException("The relay startup selection exceeds its supported size.");
            var value=new JavaScriptSerializer().Deserialize<DesktopRelayLaunch>(File.ReadAllText(path));
            Verify(store,profile,runtime,value,false);
            var bootstrap=new JavaScriptSerializer {MaxJsonLength=1024*1024}.Deserialize<DesktopRelayBootstrap>(File.ReadAllText(value.ReferencePath));
            if(RuntimeCompatibility.Hash(bootstrap.NativeCore)!=RuntimeCompatibility.CoreHash) throw new IOException("The selected native core changed before relay startup.");
            if(!String.IsNullOrEmpty(start.EnvironmentVariables["CODEX_CLI_PATH"]))
                throw new IOException("Remove the pre-existing core override before selecting the beta relay qualification path.");
            var directory=Path.Combine(store.Root,"research","desktop-relay-live",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);value.SnapshotPath=Path.Combine(directory,"snapshot.json");
            start.EnvironmentVariables["CODEX_CLI_PATH"]=value.HelperPath;
            start.EnvironmentVariables["CODEX_DOCK_DESKTOP_RELAY_REFERENCE"]=value.ReferencePath;
            start.EnvironmentVariables["CODEX_DOCK_DESKTOP_RELAY_SHA256"]=value.ReferenceHash;
            start.EnvironmentVariables["CODEX_DOCK_DESKTOP_RELAY_SNAPSHOT"]=value.SnapshotPath;
            return value;
        }
    }
}
