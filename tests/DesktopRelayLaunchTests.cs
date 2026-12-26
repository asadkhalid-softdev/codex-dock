using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class DesktopRelayLaunchTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"relay-startup");Directory.CreateDirectory(directory);
        var store=new ProfileStore(Path.Combine(directory,"registry"));var profile=store.Add("Beta");
        var beta=Path.Combine(store.Root,"feasibility","beta");Directory.CreateDirectory(beta);
        store.Update(s=>{var p=s.Profiles.Single();p.Root=beta;p.WebDirectory=Path.Combine(beta,"web");return true;});profile=store.Read().Single();
        var start=new ProcessStartInfo("unused");start.EnvironmentVariables["CODEX_DOCK_DESKTOP_RELAY_REFERENCE"]="inherited-other-account";
        Assert(DesktopRelayLaunchSettings.Apply(store,profile,"fixture-runtime",start)==null && start.EnvironmentVariables["CODEX_DOCK_DESKTOP_RELAY_REFERENCE"]==null,
            "Normal account startup has no implicit relay selection and removes inherited qualification controls");
        var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
        var helperHash=RuntimeCompatibility.Hash(executable);var helper=Path.Combine(store.Root,"components",helperHash,"HarnessRelay.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(helper));File.Copy(executable,helper);
        var home=AccountIdentity.Home(profile);
        var plan=new DesktopRelayBootstrap {Schema=1,QualificationOnly=true,NativeCore=Path.Combine(directory,"fixture-native-core.exe"),NativeCoreHash=RuntimeCompatibility.CoreHash,
            FrontendArguments=new[]{"app-server"},NativeBootstrapArguments=new[]{"--plugin-mcp-launch-cwd","fixture@local","fixture",home},
            InheritedEnvironment=new Dictionary<string,string>(),NativeEnvironment=new Dictionary<string,string>()};
        var json=new JavaScriptSerializer();var body=json.Serialize(plan);var referenceHash=ManagedHookRegistration.Digest(body);
        var reference=Path.Combine(store.Root,"research","desktop-relay-references",referenceHash,"reference.json");
        Directory.CreateDirectory(Path.GetDirectoryName(reference));File.WriteAllText(reference,body);
        var selection=new DesktopRelayLaunch {Schema=1,QualificationOnly=true,ProfileId=profile.Id,RuntimeStamp="fixture-runtime",HelperPath=helper,HelperHash=helperHash,ReferencePath=reference,ReferenceHash=referenceHash};
        var selectionFile=DesktopRelayLaunchSettings.ConfigurationPath(store,profile.Id);File.WriteAllText(selectionFile,json.Serialize(selection));
        Throws(()=>DesktopRelayLaunchSettings.Verify(store,new Profile {Id="default",IsDefault=true},"fixture-runtime",selection,false),"Beta relay selection cannot change the default account's launch");
        Throws(()=>DesktopRelayLaunchSettings.Verify(store,profile,"new-runtime",selection,false),"A changed runtime cannot reuse a relay bootstrap selection");
        Throws(()=>DesktopRelayLaunchSettings.Apply(store,profile,"fixture-runtime",new ProcessStartInfo("unused")),"A missing or changed real core fails before Desktop creation");
        selection.SnapshotPath=Path.Combine(store.Root,"research","desktop-relay-live",Guid.NewGuid().ToString("N"),"snapshot.json");
        DesktopRelayLaunchSettings.Verify(store,profile,"fixture-runtime",selection);
        Assert(DesktopRelayLaunchSettings.ValidShape(selection,true),"A live-source record retains a distinct qualified observation location");
        Throws(()=>DesktopRelayLaunchSettings.Verify(store,profile,"fixture-runtime",selection,false),"A prior live snapshot cannot be reused as a new launch selection");
        NativeProfileSessions sessions=null;Process process=null;
        var coordinator=new OwnershipCoordinator(store.Root);
        try
        {
            sessions=new NativeProfileSessions(store,"fixture-runtime",p=>"trusted-fixture-hooks",()=>true);
            // Explicit controlled process fixture: exercises persistence and
            // identity, not actual Desktop transport or native-core bootstrap.
            sessions.LaunchTracked(profile,new ProcessStartInfo(executable,"--native-session-root "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true},p=>{
                var wait=Stopwatch.StartNew();while(!File.Exists(Path.Combine(directory,"ready")) && wait.ElapsedMilliseconds<5000) Thread.Sleep(10);
                if(!File.Exists(Path.Combine(directory,"ready"))) throw new Exception("Relay startup fixture did not become ready.");return p.Id;
            },executable,directory,selection);
            var binding=sessions.GetBinding(profile);var scope=binding.Fence.Export();process=Process.GetProcessById(scope.RootPid);var pinned=process.Handle;
            var saved=json.Deserialize<NativeSessionState>(File.ReadAllText(Path.Combine(store.Root,"native-sessions.json")));
            Assert(saved.Schema==2 && saved.Scopes.Single().RelayLaunch.HelperHash==helperHash && saved.Scopes.Single().RelayLaunch.QualificationOnly,
                "Startup atomically saves a schema-2 native source with the exact relay identity, without promoting its observation");
            coordinator.BeginTurn(profile.Id,directory,"unresolved-session","turn");
            File.Delete(selectionFile);
            new NativeOwnershipRuntime(p=>sessions.GetBinding(p)).RequireReady(profile);
            Assert(binding.Fence.Export().Generation==scope.Generation,"Changing the next-launch selector cannot replace an already-open account's captured source");
            sessions.Dispose();sessions=new NativeProfileSessions(store,"fixture-runtime",p=>"trusted-fixture-hooks",()=>true);
            sessions.Recover(profile,scope.RootPid,scope.RootBirth);
            var recovered=sessions.GetBinding(profile);
            Assert(!process.HasExited && recovered.Fence.Export().Generation==scope.Generation,"Dock restart recovers the same living native process and frozen relay launch identity");
            var bytes=File.ReadAllBytes(helper);File.AppendAllText(helper,"changed");
            Throws(()=>new NativeOwnershipRuntime(p=>sessions.GetBinding(p)).RequireReady(profile),"Changing a captured relay component blocks subsequent managed admission");
            Assert(json.Deserialize<NativeSessionState>(File.ReadAllText(Path.Combine(store.Root,"native-sessions.json"))).Scopes.Single().Scope.ObservationLost,
                "Relay identity loss is persisted before source reuse");
            File.WriteAllBytes(helper,bytes);
            Throws(()=>new NativeOwnershipRuntime(p=>sessions.GetBinding(p)).RequireReady(profile),"Restoring relay bytes cannot erase an observed unverified interval");
            Assert(coordinator.Read().Leases.Single().Turns.Contains("unresolved-session|turn") && coordinator.Read().Leases.Single().Owner==profile.Id,
                "Relay/source failure never clears unresolved work or checkout ownership");
            var incompatible=new ProfileStore(Path.Combine(directory,"legacy-reader"));saved.Schema=1;
            File.WriteAllText(Path.Combine(incompatible.Root,"native-sessions.json"),json.Serialize(saved));
            Throws(()=>new NativeProfileSessions(incompatible,"fixture-runtime",p=>"trusted-fixture-hooks",()=>true),"A schema-1 source cannot silently ignore a recorded relay extension");
        }
        finally
        {
            File.WriteAllText(Path.Combine(directory,"release"),"");if(sessions!=null) sessions.Dispose();
            if(process!=null) {Assert(process.WaitForExit(7000) && process.ExitCode==0,"The controlled account fixture exits normally after observer recovery");process.Dispose();}
        }
        return checks;
    }
}
