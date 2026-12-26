using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using CodexDock;

// Transport qualification tool. The explicit Desktop candidate supports the
// observed unpackaged bootstrap only; it rejects registered-package flags.
internal static class HarnessRelayProgram
{
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length==2 && args[0]=="--observe")
            {
                var endpointFile=new FileInfo(args[1]);
                if(!Path.IsPathRooted(args[1]) || endpointFile.Length>65536) throw new IOException("Invalid qualification snapshot descriptor.");
                var endpoint=new JavaScriptSerializer().Deserialize<HarnessEndpoint>(File.ReadAllText(args[1]));
                Console.WriteLine(HarnessSnapshotClient.Read(endpoint));return 0;
            }
            var reference=Environment.GetEnvironmentVariable("CODEX_DOCK_DESKTOP_RELAY_REFERENCE");
            if(!String.IsNullOrEmpty(reference)) return DesktopCandidate(args,reference);
            var nativeStart=args.Length>=3 && args[2]=="--" ? 3 : args.Length>=5 && args[2]=="--snapshot" && args[4]=="--" ? 5 : -1;
            if(nativeStart<0 || args.Length<=nativeStart || args[0]!="--core" || !Path.IsPathRooted(args[1]))
                throw new ArgumentException("Supply --core absolute-core-path [--snapshot unique-descriptor-path] -- native-core-arguments.");
            if(RuntimeCompatibility.Hash(args[1])!=RuntimeCompatibility.CoreHash) throw new IOException("Unrecognized core bytes.");
            var backend=new ProcessStartInfo(args[1],String.Join(" ",args.Skip(nativeStart).Select(DesktopRuntime.Quote)));
            var activity=new HarnessActivity();HarnessSnapshotServer snapshots=null;
            try {return HarnessRelay.Run(backend,Console.OpenStandardInput(),Console.OpenStandardOutput(),Console.OpenStandardError(),activity,
                core=>{if(nativeStart==5) snapshots=new HarnessSnapshotServer(activity,core,args[3]);});}
            finally {if(snapshots!=null) snapshots.Dispose();}
        }
        catch(Exception) {Console.Error.WriteLine("Codex Dock harness relay could not start or complete its native stream connection.");return 1;}
    }

    private static int DesktopCandidate(string[] args,string reference)
    {
        // Explicit development path only. The normal launcher, compatibility
        // policy and portable package do not select or distribute this tool.
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock");
        var beta=Path.Combine(root,"feasibility","beta");
        var home=Path.Combine(beta,"codex");
        var environment=Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(p=>(string)p.Key,p=>(string)p.Value,StringComparer.OrdinalIgnoreCase);
        string value;
        if(!environment.TryGetValue("CODEX_HOME",out value) || !String.Equals(Path.GetFullPath(value),home,StringComparison.OrdinalIgnoreCase) ||
            !environment.TryGetValue("CODEX_SQLITE_HOME",out value) || !String.Equals(Path.GetFullPath(value),Path.Combine(home,"sqlite"),StringComparison.OrdinalIgnoreCase) ||
            !new ProfileStore(root).Read().Any(p=>!p.IsDefault && String.Equals(p.Root,beta,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Only the dedicated existing beta fixture can qualify Desktop relay startup.");
        var file=new FileInfo(reference);
        if(!Path.IsPathRooted(reference) || file.Length>1024*1024 || !environment.TryGetValue("CODEX_DOCK_DESKTOP_RELAY_SHA256",out value) || RuntimeCompatibility.Hash(reference)!=value)
            throw new IOException("The exact reviewed bootstrap reference is unavailable or changed.");
        var plan=new JavaScriptSerializer {MaxJsonLength=1024*1024}.Deserialize<DesktopRelayBootstrap>(File.ReadAllText(reference));
        var own=System.Reflection.Assembly.GetExecutingAssembly().Location;
        var auxiliary=!args.Contains("app-server");
        var control=plan.IsStartupControl(args);
        var start=control ? plan.PrepareStartupControl(args,own,environment,RuntimeCompatibility.Hash) :
            auxiliary ? plan.PrepareAuxiliary(args,own,environment,RuntimeCompatibility.Hash) : plan.Prepare(args,own,environment,RuntimeCompatibility.Hash);
        foreach(var key in new[]{"CODEX_DOCK_DESKTOP_RELAY_REFERENCE","CODEX_DOCK_DESKTOP_RELAY_SHA256","CODEX_DOCK_DESKTOP_RELAY_SNAPSHOT"}) start.EnvironmentVariables.Remove(key);
        if(auxiliary || control) return HarnessRelay.Run(start,Console.OpenStandardInput(),Console.OpenStandardOutput(),Console.OpenStandardError(),new HarnessActivity(),null,false);
        var snapshot=Environment.GetEnvironmentVariable("CODEX_DOCK_DESKTOP_RELAY_SNAPSHOT");
        var research=Path.GetFullPath(Path.Combine(root,"research"))+Path.DirectorySeparatorChar;
        if(String.IsNullOrWhiteSpace(snapshot) || !Path.IsPathRooted(snapshot) || !Path.GetFullPath(snapshot).StartsWith(research,StringComparison.OrdinalIgnoreCase) || File.Exists(snapshot))
            throw new IOException("A fresh local research snapshot is required for relay qualification.");
        var activity=new HarnessActivity();HarnessSnapshotServer snapshots=null;
        try {return HarnessRelay.Run(start,Console.OpenStandardInput(),Console.OpenStandardOutput(),Console.OpenStandardError(),activity,
            core=>snapshots=new HarnessSnapshotServer(activity,core,snapshot));}
        finally {if(snapshots!=null) snapshots.Dispose();}
    }
}
