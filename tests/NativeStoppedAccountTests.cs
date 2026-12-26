using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class NativeStoppedAccountTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static void WaitFor(Func<bool> done,string reason)
    {var clock=Stopwatch.StartNew();while(!done()) {if(clock.ElapsedMilliseconds>8000) throw new Exception(reason);Thread.Sleep(10);}}
    private static NativeRuntimeBinding Launch(NativeProfileSessions sessions,Profile profile,string directory)
    {
        Directory.CreateDirectory(directory);var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        sessions.LaunchTracked(profile,new ProcessStartInfo(exe,"--native-history-root "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true},p=>{
            WaitFor(()=>File.Exists(Path.Combine(directory,"ready")),"The shutdown fixture did not start.");return p.Id;
        },exe,directory);
        var binding=sessions.GetBinding(profile);binding.Fence.BeforeFirstManagedTool();binding.PersistScope(binding.Fence.Export());return binding;
    }
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"stopped-account");Directory.CreateDirectory(directory);
        var sourceDirectory=Path.Combine(directory,"source");var targetDirectory=Path.Combine(directory,"target");var reopenedDirectory=Path.Combine(directory,"reopened");
        var profiles=new ProfileStore(Path.Combine(directory,"profiles"));var source=profiles.Add("Source");var target=profiles.Add("Target");
        var trusted=true;var refreshes=0;
        Action<Profile,string> refresh=(p,cwd)=>{refreshes++;if(!trusted) throw new IOException("Controlled trust-read failure.");};
        Func<NativeProfileSessions> open=()=>new NativeProfileSessions(profiles,"shutdown-fixture",p=>"controlled trusted definitions",()=>true,refresh);
        NativeProfileSessions sessions=open();Process sourceRoot=null,targetRoot=null,child=null,reopenedRoot=null;
        try
        {
            Assert(!sessions.VerifyStoppedAccount(source,directory,false),"An account with no startup history has no shutdown proof.");
            var first=Launch(sessions,source,sourceDirectory);var previous=first.Fence.Export();
            sourceRoot=Process.GetProcessById(previous.RootPid);var pinnedSource=sourceRoot.Handle;
            var targetBinding=Launch(sessions,target,targetDirectory);var targetRecord=targetBinding.Fence.Export();
            targetRoot=Process.GetProcessById(targetRecord.RootPid);var pinnedTarget=targetRoot.Handle;
            Assert(!sessions.VerifyStoppedAccount(source,directory,false),"A living account root cannot be certified stopped.");
            var ownership=new OwnershipCoordinator(profiles.Root);
            ownership.BeginTurn(source.Id,directory,"session","turn");
            ownership.BeforeTool(source.Id,directory,"session","turn","tool");
            ownership.ChildActivity(source.Id,"session","turn","agent",true);
            File.WriteAllText(Path.Combine(sourceDirectory,"start-child"),"");
            WaitFor(()=>File.Exists(Path.Combine(sourceDirectory,"child.json")),"The shutdown fixture descendant did not start.");
            var childInfo=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(Path.Combine(sourceDirectory,"child.json")));
            child=Process.GetProcessById((int)childInfo["pid"]);var pinnedChild=child.Handle;
            var runtime=new NativeOwnershipRuntime(p=>sessions.GetBinding(p),verifyStoppedFor:(p,cwd,fresh)=>sessions.VerifyStoppedAccount(p,cwd,fresh));
            using(var broker=new CommandBroker(profiles,runtime.RequireReady,runtime.VerifyIdle,runtime.CompletionSource,runtime))
            {
                CommandBrokerClient.Handoff(profiles.Root,"handoff-request",source.Id,directory,target.Id);
                File.WriteAllText(Path.Combine(sourceDirectory,"release"),"");
                Assert(sourceRoot.WaitForExit(8000) && !child.HasExited,"The root exits without terminating its independent descendant.");
                Assert(!sessions.VerifyStoppedAccount(source,directory,false),"Root exit alone cannot establish whole-account shutdown.");
                Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id),"A surviving descendant blocks broker handoff after root exit.");
                using(var missing=open())
                    Assert(!missing.VerifyStoppedAccount(source,directory,false),"A reopened journal without the original observer cannot certify the surviving group.");
                File.WriteAllText(Path.Combine(sourceDirectory,"release-child"),"");
                Assert(child.WaitForExit(8000) && child.ExitCode==0,"The remaining descendant finishes normally without cancellation.");
                using(var missing=open())
                    Assert(!missing.VerifyStoppedAccount(source,directory,false),"An empty named job cannot replace the original observer before its durable checkpoint.");
                Assert(sessions.VerifyStoppedAccount(source,directory,false),"The retained original observer certifies the entire account group empty.");
                Throws(()=>runtime.RequireReady(source),"Shutdown proof never authorizes model or tool admission.");
                runtime.RequireHandoffSource(source);
                var status=CommandBrokerClient.Status(profiles.Root);
                Assert(status.ReadinessErrors[source.Id]!=null && status.HandoffSourceErrors[source.Id]==null && status.ReadinessErrors[target.Id]==null,
                    "Broker status distinguishes a stopped handoff source from a ready destination.");
                Assert(status.NativeActivity[source.Id].KernelQuiescent,"A stopped source exposes an exact-group empty display snapshot.");
                Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id),"Shutdown does not erase the model barrier.");
                ownership.EndTurn(source.Id,"session","turn",false);
                Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id),"Shutdown does not erase the tool barrier.");
                ownership.AfterTool(source.Id,"session","turn","tool");
                Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id),"Shutdown does not erase the child barrier.");
                ownership.ChildActivity(source.Id,"session","turn","agent",false);
                using(var launch=new Mutex(false,"Local\\CodexDock.DesktopLaunch"))
                {
                    launch.WaitOne();
                    try {Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id),"A concurrent account launch refuses handoff without waiting on the broker.");}
                    finally {launch.ReleaseMutex();}
                }
                trusted=false;
                Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id),"Fresh trust-read failure rejects a previously available shutdown handoff.");
                Assert(ownership.Read().Leases.Single().Owner==source.Id && ownership.Read().Leases.Single().PendingTarget==target.Id,
                    "Rejected handoffs preserve both source ownership and the explicit target.");
                trusted=true;
                sessions.Dispose();sessions=open();sessions.Recover(target,targetRecord.RootPid,targetRecord.RootBirth);
                Assert(sessions.VerifyStoppedAccount(source,directory,false),"The durable exact-group shutdown proof survives companion restart.");
                var before=refreshes;
                CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id);
                Assert(ownership.Read().Leases.Single().Owner==target.Id && ownership.Read().Leases.Single().PendingTarget==null && refreshes>=before+2,
                    "Broker transfer commits only after shutdown, clean ledger, and fresh trust for both accounts.");
                var reopened=Launch(sessions,source,reopenedDirectory);var record=reopened.Fence.Export();
                reopenedRoot=Process.GetProcessById(record.RootPid);var pinnedReopened=reopenedRoot.Handle;
                Assert(!sessions.VerifyStoppedAccount(source,directory,false),"An old shutdown checkpoint cannot certify a newly opened account generation.");
                Throws(()=>runtime.VerifyIdle(source,directory),"The reopened account still needs qualified live harness coverage.");
            }
        }
        finally
        {
            foreach(var path in new[]{sourceDirectory,targetDirectory,reopenedDirectory})
            {Directory.CreateDirectory(path);File.WriteAllText(Path.Combine(path,"release"),"");File.WriteAllText(Path.Combine(path,"release-child"),"");}
            foreach(var process in new[]{sourceRoot,targetRoot,child,reopenedRoot}) if(process!=null) {process.WaitForExit(8000);process.Dispose();}
            sessions.Dispose();
        }
        return checks;
    }
}
