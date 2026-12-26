using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using CodexDock;

internal static class DesktopRelayLaunchProbe
{
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length!=1 && args.Length!=2) throw new ArgumentException("Supply the beta profile ID and optionally an inactive candidate file for a launch preview.");
            var store=new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock"));
            var profile=store.Read().Single(p=>p.Id==args[0]);
            var inventory=DesktopRuntime.Inventory();var exe=DesktopRuntime.FindExecutable(inventory);DesktopRuntime.CheckCompatibility(exe);
            var stamp=String.Join("|",RuntimeCompatibility.DesktopPackage,RuntimeCompatibility.PrimaryRuntime,DesktopRuntime.ValidatedBundleHash,RuntimeCompatibility.CoreHash);
            var start=DesktopRuntime.LaunchSettings(profile,exe);
            DesktopRelayLaunch value;
            if(args.Length==2)
            {
                var file=new FileInfo(args[1]);
                if(!Path.IsPathRooted(args[1]) || file.Length>65536) throw new IOException("Invalid candidate preview file.");
                value=new JavaScriptSerializer().Deserialize<DesktopRelayLaunch>(File.ReadAllText(args[1]));
                DesktopRelayLaunchSettings.Verify(store,profile,stamp,value,false);
                var plan=new JavaScriptSerializer {MaxJsonLength=1024*1024}.Deserialize<DesktopRelayBootstrap>(File.ReadAllText(value.ReferencePath));
                if(RuntimeCompatibility.Hash(plan.NativeCore)!=RuntimeCompatibility.CoreHash) throw new IOException("Candidate native core bytes changed.");
            }
            else value=DesktopRelayLaunchSettings.Apply(store,profile,stamp,start);
            if(value==null) throw new IOException("No explicit beta relay selection is staged.");
            Console.WriteLine(new JavaScriptSerializer().Serialize(new {processesStarted=0,qualificationOnly=true,profileId=profile.Id,
                desktopExecutable=start.FileName,home=start.EnvironmentVariables["CODEX_HOME"],sqlite=start.EnvironmentVariables["CODEX_SQLITE_HOME"],
                relay=value.HelperPath,helperHash=value.HelperHash,referenceHash=value.ReferenceHash,snapshot=value.SnapshotPath,candidateOnly=args.Length==2}));
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine("Relay launch preview failed: "+error.Message);return 1;}
    }
}
