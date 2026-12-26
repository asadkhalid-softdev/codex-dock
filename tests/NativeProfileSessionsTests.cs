using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class NativeProfileSessionsTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static void WaitFor(Func<bool> done,string reason)
    {var clock=Stopwatch.StartNew();while(!done()) {if(clock.ElapsedMilliseconds>5000) throw new Exception(reason);Thread.Sleep(10);}}
    public static int Fixture(string directory)
    {
        File.WriteAllText(Path.Combine(directory,"ready"),"");var clock=Stopwatch.StartNew();Process child=null;
        try
        {
            while(!File.Exists(Path.Combine(directory,"release")) && clock.ElapsedMilliseconds<25000)
            {
                if(child==null && File.Exists(Path.Combine(directory,"start-child")))
                {
                    child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--enrollment-descendant 2500") {UseShellExecute=false,CreateNoWindow=true});
                    var path=Path.Combine(directory,"child.json");
                    File.WriteAllText(path+".pending",new JavaScriptSerializer().Serialize(new {pid=child.Id,birth=child.StartTime.ToUniversalTime().Ticks}));File.Move(path+".pending",path);
                }
                Thread.Sleep(10);
            }
            return File.Exists(Path.Combine(directory,"release")) ? 0 : 1;
        }
        finally {if(child!=null) {child.WaitForExit(5000);child.Dispose();}}
    }
    private static NativeSessionState Read(string root)
    {return new JavaScriptSerializer().Deserialize<NativeSessionState>(File.ReadAllText(Path.Combine(root,"native-sessions.json")));}
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"native-session-recovery");Directory.CreateDirectory(directory);
        var profiles=new ProfileStore(Path.Combine(directory,"profiles"));var profile=profiles.Add("Alpha");profiles.Add("Beta");
        var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        var start=new ProcessStartInfo(exe,"--native-session-root "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true};
        var stamp="trusted-exact-definitions";var broker=false;Process main=null;NativeProfileSessions sessions=null;
        Func<Profile,string> guard=p=>stamp;
        try
        {
            sessions=new NativeProfileSessions(profiles,"runtime",guard,()=>broker);
            Throws(()=>sessions.LaunchTracked(profile,start,p=>p.Id,exe,directory),"A missing broker prevents native profile creation");
            Assert(Read(profiles.Root).Scopes.Count==0,"A refused launch creates no native startup provenance");
            broker=true;
            sessions.LaunchTracked(profile,start,p=>{
                Assert(sessions.GetBinding(profile)==null,"Startup hooks can query readiness without blocking on the launch lock");
                WaitFor(()=>File.Exists(Path.Combine(directory,"ready")),"The native fixture did not start");return p.Id;
            },exe,directory);
            var first=sessions.GetBinding(profile);var initial=first.Fence.Export();
            main=Process.GetProcessById(initial.RootPid);var pinned=main.Handle;
            Assert(!initial.SealedBeforeFirstTool && Read(profiles.Root).Scopes.Single().Scope.RootPid==main.Id,"Startup identity is durable while tool admission has not yet sealed infrastructure");
            Throws(()=>sessions.LaunchTracked(profile,start,p=>p.Id,exe,directory),"An already-connected account cannot start a duplicate native profile");
            sessions.Dispose();
            Assert(!main.HasExited,"Closing Dock's observer handles preserves the native account process");
            sessions=new NativeProfileSessions(profiles,"runtime",guard,()=>broker);
            sessions.Recover(profile,main.Id,initial.RootBirth);
            var restored=sessions.GetBinding(profile);
            Assert(!restored.Fence.Read().Verified && restored.Fence.Export().Generation==initial.Generation,"An unsealed journal recovers its exact source without inventing idle proof");
            var runtime=new NativeOwnershipRuntime(p=>sessions.GetBinding(p));
            var input=new Dictionary<string,object>{{"hook_event_name","PreToolUse"},{"cwd",directory}};
            var proof=runtime.BeforeTool(profile,input,main.Id);
            Assert(proof.SealedBeforeFirstTool && Read(profiles.Root).Scopes.Single().Scope.SealedBeforeFirstTool,"First tool admission persists the infrastructure seal before returning proof");
            var coordinator=new OwnershipCoordinator(profiles.Root);
            coordinator.BeforeNativeCommand(profile.Id,directory,"session","turn","tool",proof);
            var forged=restored.Fence.Export();forged.Infrastructure.Clear();
            Throws(()=>restored.PersistScope(forged),"A persisted infrastructure seal cannot be expanded or replaced");
            File.WriteAllText(Path.Combine(directory,"start-child"),"");
            WaitFor(()=>File.Exists(Path.Combine(directory,"child.json")),"The bounded descendant did not start");
            var child=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(directory,"child.json")));
            Assert(restored.Fence.Read().Work.Any(p=>p.Pid==(int)child["pid"]),"The registered source sees a real command descendant after admission");
            sessions.Dispose();
            sessions=new NativeProfileSessions(profiles,"runtime",guard,()=>broker);
            sessions.Recover(profile,main.Id,initial.RootBirth);
            var recovered=sessions.GetBinding(profile);
            Assert(recovered.Fence.Read().Work.Any(p=>p.Pid==(int)child["pid"]),"Restarting Dock recovers a sealed source with the same living descendant");
            Assert(Read(profiles.Root).Scopes.Count==1 && coordinator.Read().Leases.Single().Tools.Count==1,"Recovery neither duplicates native sources nor clears unresolved ownership activity");
            sessions.Dispose();
            using(var changed=new NativeProfileSessions(profiles,"another-runtime",guard,()=>broker))
                Throws(()=>changed.Recover(profile,main.Id,initial.RootBirth),"A different runtime cannot reuse a saved native source");
            sessions=new NativeProfileSessions(profiles,"runtime",guard,()=>broker);
            Throws(()=>sessions.Recover(profile,main.Id,initial.RootBirth+1),"Recovery rejects a reused PID or changed creation identity");
            sessions.Recover(profile,main.Id,initial.RootBirth);
            runtime=new NativeOwnershipRuntime(p=>sessions.GetBinding(p));
            stamp="changed-definitions";
            Throws(()=>runtime.RequireReady(profile),"Changing the managed guard invalidates the recovered native source");
            Assert(Read(profiles.Root).Scopes.Single().Scope.ObservationLost,"Guard loss is written to the native startup journal");
            stamp="trusted-exact-definitions";
            Throws(()=>runtime.RequireReady(profile),"Restoring definitions cannot erase an observed unguarded interval");
            sessions.Dispose();sessions=new NativeProfileSessions(profiles,"runtime",guard,()=>broker);
            Throws(()=>sessions.Recover(profile,main.Id,initial.RootBirth),"Native source invalidation survives a Dock restart");
            Assert(coordinator.Read().Leases.Single().Owner==profile.Id && coordinator.Read().Leases.Single().Tools.Count==1,"An invalidated startup source preserves its owner's unresolved command");
            File.WriteAllText(Path.Combine(directory,"release"),"");
            Assert(main.WaitForExit(7000) && main.ExitCode==0,"The controlled account and child finish normally without cancellation");
            sessions.Dispose();
            File.Delete(Path.Combine(profiles.Root,"native-sessions.json"));
            Throws(()=>new NativeProfileSessions(profiles,"runtime",guard,()=>broker),"A missing initialized startup journal cannot create replacement provenance");
            Assert(coordinator.Read().Leases.Single().Owner==profile.Id,"Missing startup metadata cannot reset checkout ownership");
        }
        finally
        {
            File.WriteAllText(Path.Combine(directory,"release"),"");
            if(sessions!=null) sessions.Dispose();if(main!=null) {main.WaitForExit(8000);main.Dispose();}
        }
        return checks+DesktopRelayLaunchTests.Run(root);
    }
}
