using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class NativeHistoryTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static void WaitFor(Func<bool> done,string reason)
    {var clock=Stopwatch.StartNew();while(!done()) {if(clock.ElapsedMilliseconds>8000) throw new Exception(reason);Thread.Sleep(10);}}
    public static int Fixture(string directory,bool descendant)
    {
        var clock=Stopwatch.StartNew();Process child=null;
        var release=Path.Combine(directory,descendant ? "release-child" : "release");
        if(!descendant) File.WriteAllText(Path.Combine(directory,"ready"),"");
        try
        {
            while(!File.Exists(release) && clock.ElapsedMilliseconds<40000)
            {
                if(!descendant && child==null && File.Exists(Path.Combine(directory,"start-child")))
                {
                    child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,
                        "--native-history-child "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true});
                    var path=Path.Combine(directory,"child.json");
                    File.WriteAllText(path+".pending",new JavaScriptSerializer().Serialize(new {pid=child.Id,birth=child.StartTime.ToUniversalTime().Ticks}));
                    File.Move(path+".pending",path);
                }
                Thread.Sleep(10);
            }
            return File.Exists(release) ? 0 : 1;
        }
        finally {if(child!=null) child.Dispose();} // Deliberately leave a living descendant after root exit.
    }
    private static NativeProfileSessions Open(ProfileStore profiles)
    {return new NativeProfileSessions(profiles,"history-fixture",p=>"controlled trusted definitions",()=>true);}
    private static NativeRuntimeBinding Launch(NativeProfileSessions sessions,Profile profile,string directory)
    {
        Directory.CreateDirectory(directory);var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        sessions.LaunchTracked(profile,new ProcessStartInfo(exe,"--native-history-root "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true},p=>{
            WaitFor(()=>File.Exists(Path.Combine(directory,"ready")),"The historical lifetime root did not start.");return p.Id;
        },exe,directory);
        var binding=sessions.GetBinding(profile);binding.Fence.BeforeFirstManagedTool();binding.PersistScope(binding.Fence.Export());return binding;
    }
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"native-history");Directory.CreateDirectory(directory);
        var firstDirectory=Path.Combine(directory,"old");var nextDirectory=Path.Combine(directory,"current");
        var profiles=new ProfileStore(Path.Combine(directory,"profiles"));var profile=profiles.Add("Source");var target=profiles.Add("Target");
        NativeProfileSessions sessions=Open(profiles);Process oldRoot=null,newRoot=null,child=null;
        try
        {
            var old=Launch(sessions,profile,firstDirectory);var previous=old.Fence.Export();
            oldRoot=Process.GetProcessById(previous.RootPid);var pinned=oldRoot.Handle;
            Assert(old.VerifyHistoricalKernelIdle(),"The first verified generation has no unresolved historical process groups.");
            var ownership=new OwnershipCoordinator(profiles.Root);
            ownership.BeforeNativeCommand(profile.Id,directory,"thread","turn","tool",previous);
            File.WriteAllText(Path.Combine(firstDirectory,"start-child"),"");
            WaitFor(()=>File.Exists(Path.Combine(firstDirectory,"child.json")),"The old generation's descendant did not start.");
            var savedChild=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(firstDirectory,"child.json")));
            child=Process.GetProcessById((int)savedChild["pid"]);var pinnedChild=child.Handle;
            ownership.AfterTool(profile.Id,"thread","turn","tool");
            ownership.EndTurn(profile.Id,"thread","turn",false);
            ownership.RequestHandoff(directory,profile.Id,target.Id);
            File.WriteAllText(Path.Combine(firstDirectory,"release"),"");
            Assert(oldRoot.WaitForExit(8000) && oldRoot.ExitCode==0 && !child.HasExited,"The old root exits normally while its descendant remains alive.");
            Assert(!Native.ProcessAlive(previous.RootPid,previous.RootBirth),"Holding an exited root's process object cannot make it a live account.");
            Throws(()=>old.Group.VerifyRetainedHandle(previous.RootPid,previous.RootBirth,previous.RetainedHandle),"A retained creation identity cannot recover a handle from an exited holder.");
            var current=Launch(sessions,profile,nextDirectory);var next=current.Fence.Export();
            newRoot=Process.GetProcessById(next.RootPid);var pinnedNew=newRoot.Handle;
            current.VerifyHarnessIdle=checkout=>true; // Controlled logical proof; not actual Desktop qualification.
            var runtime=new NativeOwnershipRuntime(p=>sessions.GetBinding(p));
            Assert(current.Fence.Read().KernelQuiescent,"The new root's own process group is quiescent while the old child remains alive.");
            Assert(!runtime.VerifyIdle(profile,directory),"An earlier live descendant blocks idle even after the command's terminal hook and account restart.");
            Throws(()=>ownership.CompleteHandoff(directory,target.Id,()=>runtime.VerifyIdle(profile,directory)),"A fresh transaction refuses transfer while the historical descendant lives.");
            Assert(ownership.Read().Leases.Single().Owner==profile.Id,"The refused transfer preserves the source owner.");
            using(var missing=Open(profiles))
            {
                missing.Recover(profile,next.RootPid,next.RootBirth);var recovered=missing.GetBinding(profile);
                recovered.VerifyHarnessIdle=checkout=>true;
                var uncertain=new NativeOwnershipRuntime(p=>missing.GetBinding(p));
                Throws(()=>uncertain.VerifyIdle(profile,directory),"A reopened journal and matching current root cannot replace the old generation's missing observer.");
                Assert(!child.HasExited && !newRoot.HasExited,"Missing historical proof never stops the surviving descendant or current root.");
            }
            File.WriteAllText(Path.Combine(firstDirectory,"release-child"),"");
            Assert(child.WaitForExit(8000) && child.ExitCode==0,"The historical descendant finishes normally without cancellation.");
            using(var missing=Open(profiles))
            {
                missing.Recover(profile,next.RootPid,next.RootBirth);var recovered=missing.GetBinding(profile);
                recovered.VerifyHarnessIdle=checkout=>true;
                var uncertain=new NativeOwnershipRuntime(p=>missing.GetBinding(p));
                Throws(()=>uncertain.VerifyIdle(profile,directory),"An empty named job after root exit still cannot replace the original observer's identity proof.");
            }
            WaitFor(()=>runtime.VerifyIdle(profile,directory),"The retained original group did not drain after normal descendant exit.");
            var journalPath=Path.Combine(profiles.Root,"native-sessions.json");
            var journal=new JavaScriptSerializer().Deserialize<NativeSessionState>(File.ReadAllText(journalPath));
            Assert(journal.Schema==3 && journal.Scopes.Single(s=>s.Scope.Generation==previous.Generation).KernelDrained &&
                !journal.Scopes.Single(s=>s.Scope.Generation==next.Generation).KernelDrained,"Only the exact historical empty group receives a durable drained checkpoint.");
            Throws(()=>old.PersistScope(old.Fence.Export()),"A drained generation cannot resume scope updates or tool admission.");
            Assert(ownership.Read().Leases.Single().Owner==profile.Id,"Saving kernel drain proof does not transfer ownership or erase logical barriers.");
            sessions.Dispose();sessions=Open(profiles);sessions.Recover(profile,next.RootPid,next.RootBirth);
            current=sessions.GetBinding(profile);current.VerifyHarnessIdle=checkout=>true;
            Assert(runtime.VerifyIdle(profile,directory),"A saved exact-group drain proof survives Dock restart without requiring the departed root.");
            ownership.CompleteHandoff(directory,target.Id,()=>runtime.VerifyIdle(profile,directory));
            Assert(ownership.Read().Leases.Single().Owner==target.Id,"The controlled handoff completes only after both historical and current process checks pass.");
            File.WriteAllText(Path.Combine(nextDirectory,"release"),"");
            Assert(newRoot.WaitForExit(8000) && newRoot.ExitCode==0,"The replacement root finishes normally after the controlled handoff.");
            sessions.Dispose();
            journal=new JavaScriptSerializer().Deserialize<NativeSessionState>(File.ReadAllText(journalPath));
            Assert(journal.Scopes.All(s=>s.KernelDrained),"Graceful Dock disposal preserves newly observed empty groups even without another handoff request.");
        }
        finally
        {
            Directory.CreateDirectory(firstDirectory);Directory.CreateDirectory(nextDirectory);
            File.WriteAllText(Path.Combine(firstDirectory,"release"),"");File.WriteAllText(Path.Combine(firstDirectory,"release-child"),"");
            File.WriteAllText(Path.Combine(nextDirectory,"release"),"");
            sessions.Dispose();
            foreach(var process in new[]{oldRoot,newRoot,child}) if(process!=null) {process.WaitForExit(8000);process.Dispose();}
        }
        return checks;
    }
}
