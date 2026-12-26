using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class NativeBrokerIntegrationTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private sealed class EmptyReader : IActivityCompletionReader
    {public ActivitySet ReadActivity(ActivitySet request,CancellationToken cancel) {return new ActivitySet();}}
    private static Dictionary<string,object> Input(string hook,string cwd,string session="session",string tool="tool")
    {return new Dictionary<string,object>{{"hook_event_name",hook},{"cwd",cwd},{"session_id",session},{"turn_id","turn"},{"tool_use_id",tool},{"tool_name","Bash"},
        {"tool_input",new Dictionary<string,object>{{"command","PRIVATE_NATIVE_COMMAND_NOT_STORED"}}}};}
    public static int Fixture(string directory)
    {
        checks=0;
        try
        {
            File.WriteAllText(Path.Combine(directory,"ready"),"");var clock=Stopwatch.StartNew();var proofPath=Path.Combine(directory,"scope.json");
            while(!File.Exists(proofPath) && clock.ElapsedMilliseconds<8000) Thread.Sleep(10);
            var saved=new JavaScriptSerializer().Deserialize<NativeFenceRecord>(File.ReadAllText(proofPath));
            var profiles=new ProfileStore(Path.Combine(directory,"profiles"));var alpha=profiles.Read().Single(p=>p.Id==saved.ProfileId);var beta=profiles.Read().Single(p=>p.Id!=alpha.Id);
            var workspace=Path.Combine(directory,"workspace");Directory.CreateDirectory(workspace);
            using(var group=ProcessGroup.Open(saved.GroupName))
            {
                var fence=NativeExecutionFence.Restore(group,saved,alpha.Id,"fixture-runtime",()=>true);
                var binding=new NativeRuntimeBinding {Group=group,Fence=fence,GuardReady=()=>true};var current=binding;
                var runtime=new NativeOwnershipRuntime(p=>p.Id==alpha.Id ? current : null,(p,b)=>new EmptyReader());
                var coordinator=new OwnershipCoordinator(profiles.Root);
                {
                    var input=Input("PreToolUse",workspace);
                    Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,input).Contains("deny"),"A failed native scope checkpoint blocks command admission");
                    Assert(coordinator.Read().NativeCommands.Count==0 && coordinator.Read().Leases.Count==0,"A checkpoint failure cannot leave an admitted native tool or claim ownership");
                    var wrongRoot=Path.Combine(directory,"wrong-active-root");Directory.CreateDirectory(wrongRoot);
                    Throws(()=>CommandBrokerClient.ReserveHarnessTurn(profiles.Root,alpha.Id,workspace,"session",Guid.NewGuid().ToString("N"),Native.CanonicalDirectory(wrongRoot)),
                        "An active-turn request with a mismatched physical checkout is rejected over authenticated IPC");
                    Assert(coordinator.Read().Leases.Count==0 && coordinator.Read().HarnessAdmissions.Count==0,
                        "A failed physical checkout precondition cannot claim another root or create a partial admission");
                    var admission=CommandBrokerClient.ReserveHarnessTurn(profiles.Root,alpha.Id,workspace,"session",Guid.NewGuid().ToString("N"));
                    Assert(coordinator.Read().Leases.Single().Turns.Single()==admission.BarrierKey && coordinator.Read().CommandTasks.Count==0,
                        "An authenticated native connection reserves model admission over IPC without an execution reservation");
                    Throws(()=>CommandBrokerClient.CompleteHarnessTurn(profiles.Root,alpha.Id,admission,"turn"),
                        "An unbound admission cannot be cleared with a terminal model request");
                    var changedAdmission=admission.Copy();changedAdmission.ScopeGeneration=Guid.NewGuid().ToString("N");
                    Throws(()=>CommandBrokerClient.BindHarnessTurn(profiles.Root,alpha.Id,changedAdmission,"turn"),
                        "A relay receipt from a different native generation cannot bind over IPC");
                    Assert(coordinator.Read().Leases.Single().Turns.Single()==admission.BarrierKey,
                        "Rejected native binding leaves the pre-start barrier in place");
                    CommandBrokerClient.BindHarnessTurn(profiles.Root,alpha.Id,admission,"turn");
                    Assert(coordinator.Read().Leases.Single().Turns.Single()=="session|turn",
                        "A generation-bound relay event replaces its IPC admission barrier with the native model turn");
                    Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,input)=="{}","Native broker admits an authenticated in-group command without rewriting it");
                    var state=coordinator.Read();var native=state.NativeCommands.Single();
                    Assert(state.Schema==6 && state.CommandTasks.Count==0 && !native.Completed && state.Leases.Single().Tools.Contains(native.ToolKey),"Native activity is saved atomically with its tool marker, without an enrollment reservation");
                    Assert(!File.ReadAllText(Path.Combine(profiles.Root,"ownership.json")).Contains("PRIVATE_NATIVE_COMMAND_NOT_STORED"),"Native command input is absent from the ownership ledger");
                    var creation=CommandBrokerClient.ReserveHarnessThread(profiles.Root,alpha.Id,workspace,Guid.NewGuid().ToString("N"));
                    Assert(creation.Creation && creation.ThreadId==null && coordinator.Read().Leases.Single().Turns.Contains(creation.BarrierKey),
                        "Authenticated new-chat admission persists a provisional barrier without fabricating a native chat ID");
                    Throws(()=>CommandBrokerClient.BindHarnessTurn(profiles.Root,alpha.Id,creation,"wrong-model"),
                        "A new-chat reservation cannot be cleared through a model-turn binding operation");
                    var wrongCreation=creation.Copy();wrongCreation.ScopeGeneration=Guid.NewGuid().ToString("N");
                    Throws(()=>CommandBrokerClient.BindHarnessThread(profiles.Root,alpha.Id,wrongCreation,"created-chat",workspace),
                        "A foreign native generation cannot confirm a created chat over IPC");
                    var anotherFolder=Path.Combine(directory,"another-folder");Directory.CreateDirectory(anotherFolder);
                    Throws(()=>CommandBrokerClient.BindHarnessThread(profiles.Root,alpha.Id,creation,"created-chat",anotherFolder),
                        "A created chat in another physical checkout cannot clear its original startup barrier");
                    CommandBrokerClient.BindHarnessThread(profiles.Root,alpha.Id,creation,"created-chat",workspace);
                    CommandBrokerClient.BindHarnessThread(profiles.Root,alpha.Id,creation,"created-chat",workspace);
                    Assert(coordinator.Read().HarnessAdmissions.Single(a=>a.RequestId==creation.RequestId).CreatedThreadId=="created-chat" &&
                        coordinator.Read().Leases.Single().Turns.SequenceEqual(new[]{"session|turn"}) && coordinator.Read().Leases.Single().Tools.Count==1,
                        "Created-chat metadata commits idempotently and clears only its startup barrier, preserving the running model and command");
                    Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PermissionRequest",workspace))=="{}","Native approval remains the harness's decision in the integrated path");
                    var model=CommandBrokerClient.ReserveHarnessTurn(profiles.Root,alpha.Id,workspace,"model-session",Guid.NewGuid().ToString("N"));
                    CommandBrokerClient.BindHarnessTurn(profiles.Root,alpha.Id,model,"model-turn");
                    Throws(()=>CommandBrokerClient.CompleteHarnessTurn(profiles.Root,alpha.Id,model,"wrong-model-turn"),
                        "A typed native completion cannot clear a different bound turn over IPC");
                    Assert(coordinator.Read().Leases.Single().Turns.Contains("model-session|model-turn"),"Rejected terminal model metadata preserves its exact active marker");
                    CommandBrokerClient.CompleteHarnessTurn(profiles.Root,alpha.Id,model,"model-turn");
                    Assert(coordinator.Read().Leases.Single().Turns.SequenceEqual(new[]{"session|turn"}) && coordinator.Read().Leases.Single().Tools.Count==2 && !coordinator.Read().NativeCommands.Single().Completed,
                        "Authenticated model completion removes only its own model marker, preserving the other turn, command and approval");
                    using(var child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--enrollment-descendant 6000") {UseShellExecute=false,CreateNoWindow=true}))
                    {
                        var pinnedChild=child.Handle;
                        try
                        {
                            Assert(fence.Read().Work.Any(p=>p.Pid==child.Id),"The integrated fence sees an actual post-admission descendant");
                            var displayed=CommandBrokerClient.Status(profiles.Root);
                            Assert(displayed.NativeActivity!=null && displayed.NativeActivity.ContainsKey(alpha.Id) && displayed.NativeActivity[alpha.Id].Verified && displayed.NativeActivity[alpha.Id].Work.Any(p=>p.Pid==child.Id),
                                "Native broker status carries fresh in-group descendant evidence across the real IPC boundary");
                            Assert(!new JavaScriptSerializer().Serialize(displayed.NativeActivity).Contains("PRIVATE_NATIVE_COMMAND_NOT_STORED"),
                                "Display activity contains process identities without exposing command content");
                            CommandBrokerClient.Handoff(profiles.Root,"handoff-request",alpha.Id,workspace,beta.Id);
                            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PreToolUse",workspace,"late-turn")).Contains("deny"),"Pending transfer blocks the old owner's new unprompted command");
                            CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("Stop",workspace));
                            Assert(coordinator.Read().Leases.Single().Turns.Contains("session|turn"),"A stop hint cannot clear a native-mode turn before terminal metadata is verified");
                            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("SessionEnd",workspace,"unrelated-session"))=="{}" && coordinator.Read().Leases.Single().Turns.Contains("session|turn"),
                                "An authenticated native SessionEnd cannot clear another session's turn");
                            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("SessionEnd",workspace))=="{}","Native SessionEnd is accepted from the account's tracked process group");
                            var ended=coordinator.Read();
                            Assert(ended.Leases.Single().Turns.Count==0 && ended.Leases.Single().Tools.Count==2 && !ended.NativeCommands.Single().Completed,
                                "Native SessionEnd clears model activity without completing a command or its approval");
                            Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",alpha.Id,workspace,beta.Id),
                                "SessionEnd cannot release an approval, command or living native descendant");
                            var exact=new ActivitySet {Turns=new HashSet<string>{"session|turn"},Commands=new HashSet<string>{native.ToolKey}};
                            var source=runtime.CompletionSource(alpha);
                            coordinator.ReconcileCompletedActivity(coordinator.Read().Revision,alpha.Id,exact,source.StillCurrent,source.NativeCommandQuiescent);
                            Assert(coordinator.Read().Leases.Single().Turns.Count==0 && !coordinator.Read().NativeCommands.Single().Completed,"Terminal model metadata does not complete a command with a living descendant");
                            Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",alpha.Id,workspace,beta.Id),"A live descendant prevents ownership transfer even after the model turn ends");
                            Assert(coordinator.Read().Leases.Single().Owner==alpha.Id,"A blocked native handoff preserves its source owner");
                            Assert(child.WaitForExit(8000) && child.ExitCode==0,"The controlled descendant finishes normally without cancellation");
                            var quiescence=Stopwatch.StartNew();
                            while(!fence.Read().KernelQuiescent && quiescence.ElapsedMilliseconds<3000) Thread.Sleep(10);
                            Assert(fence.Read().KernelQuiescent,"The actual kernel job, rather than only the child exit handle, reaches quiescence: "+
                                new JavaScriptSerializer().Serialize(new {Kernel=fence.Read(),Members=group.ProcessIds(),Source=fence.Export()}));
                            Assert(!coordinator.ReconcileCompletedActivity(coordinator.Read().Revision,alpha.Id,exact,()=>true),"Missing native proof cannot be replaced with terminal history alone");
                            var revision=coordinator.Read().Revision;
                            Assert(!coordinator.ReconcileCompletedActivity(revision,alpha.Id,exact,()=>true,n=>{n.Completed=true;return false;}) && !coordinator.Read().NativeCommands.Single().Completed,
                                "A completion provider cannot mutate ledger state through its proof argument");
                            Assert(!coordinator.ReconcileCompletedActivity(revision-1,alpha.Id,exact,source.StillCurrent,source.NativeCommandQuiescent),"Stale native metadata cannot alter a newer ownership revision");
                            current=new NativeRuntimeBinding {Group=group,Fence=fence,GuardReady=()=>true};
                            Assert(!coordinator.ReconcileCompletedActivity(revision,alpha.Id,exact,source.StillCurrent,source.NativeCommandQuiescent),"A replaced runtime binding invalidates an outstanding completion read");
                            current=binding;
                            Assert(coordinator.ReconcileCompletedActivity(revision,alpha.Id,exact,source.StillCurrent,source.NativeCommandQuiescent),
                                "Exact terminal history plus a fresh native process fence completes the recorded command: "+new JavaScriptSerializer().Serialize(new {State=coordinator.Read(),Kernel=fence.Read(),Current=source.StillCurrent(),ExpectedRevision=revision}));
                            state=coordinator.Read();
                            Assert(state.NativeCommands.Single().Completed && state.Leases.Single().Tools.Count==0,"Native completion resolves its tool and matching approval marker");
                            Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",alpha.Id,workspace,beta.Id),
                                "Empty ledger activity and native quiescence cannot replace qualified logical harness coverage");
                            Assert(coordinator.Read().Leases.Single().Owner==alpha.Id && coordinator.Read().Leases.Single().PendingTarget==beta.Id,
                                "An unavailable logical harness proof preserves the pending handoff and original owner");
                            // This controlled fixture has no native model/provider
                            // paths; its explicit oracle is not production evidence.
                            File.WriteAllText(Path.Combine(directory,"controlled-harness-idle"),"");
                            try {CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",alpha.Id,workspace,beta.Id);}
                            catch(Exception error) {throw new Exception(new JavaScriptSerializer().Serialize(new {State=coordinator.Read(),Kernel=fence.Read()}),error);}
                            Assert(coordinator.Read().Leases.Single().Owner==beta.Id,"The integrated native path transfers one owner after all barriers finish");
                            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PreToolUse",workspace,"former-owner")).Contains("deny"),"The former owner remains blocked after native handoff");
                            Assert(((Dictionary<string,object>)input["tool_input"])["command"].Equals("PRIVATE_NATIVE_COMMAND_NOT_STORED") && coordinator.Read().CommandTasks.Count==0,
                                "Native handoff never changes the command or creates a custom runner reservation");
                        }
                        finally {child.WaitForExit(8000);}
                    }
                }
            }
            File.WriteAllText(Path.Combine(directory,"result.json"),new JavaScriptSerializer().Serialize(new {checks=checks}));return 0;
        }
        catch(Exception error) {File.WriteAllText(Path.Combine(directory,"failure.txt"),error.ToString());return 1;}
    }
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"native-broker-integration");Directory.CreateDirectory(directory);
        var profiles=new ProfileStore(Path.Combine(directory,"profiles"));var alpha=profiles.Add("Alpha");var beta=profiles.Add("Beta");
        var targetDirectory=Path.Combine(directory,"target");Directory.CreateDirectory(targetDirectory);
        var targetSessions=new NativeProfileSessions(profiles,"fixture-runtime",p=>"controlled trusted definitions",()=>true);
        try
        {
        var targetExe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        targetSessions.LaunchTracked(beta,new ProcessStartInfo(targetExe,"--native-session-root "+DesktopRuntime.Quote(targetDirectory)) {UseShellExecute=false,CreateNoWindow=true},p=>{
            var ready=Stopwatch.StartNew();while(!File.Exists(Path.Combine(targetDirectory,"ready")) && ready.ElapsedMilliseconds<8000) Thread.Sleep(10);
            if(!File.Exists(Path.Combine(targetDirectory,"ready"))) throw new Exception("The target account fixture did not start.");return p.Id;
        },targetExe,targetDirectory);
        var targetBinding=targetSessions.GetBinding(beta);
        using(var group=ProcessGroup.Create("Local\\CodexDock.NativeBrokerTest."+Guid.NewGuid().ToString("N")))
        {
            var fence=NativeExecutionFence.BeginGuardedStartup(group,alpha.Id,"fixture-runtime",()=>true,()=>true);
            var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
            using(var process=JobProcess.Start(new ProcessStartInfo(exe,"--native-broker-root "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true},group))
            {
                var birth=process.StartTime.ToUniversalTime().Ticks;var retained=group.KeepAliveIn(process.Id,birth);
                fence.BindRoot(process,process.Id,birth,retained);
                // The fixture cannot execute tools before receiving scope.json.
                // Let its runtime/console infrastructure start before sealing,
                // as the real pre-tool callback does after Desktop is running.
                var startup=Stopwatch.StartNew();
                while(!File.Exists(Path.Combine(directory,"ready")) && startup.ElapsedMilliseconds<8000) Thread.Sleep(10);
                if(!File.Exists(Path.Combine(directory,"ready"))) throw new Exception("The native fixture did not finish starting.");
                fence.BeforeFirstManagedTool();
                // Match deployment: the broker is outside the account job, so
                // its Git discovery helpers cannot become account descendants.
                var binding=new NativeRuntimeBinding {Group=group,Fence=fence,GuardReady=()=>true};
                var checkpoints=0;
                binding.PersistScope=record=>{
                    if(Interlocked.Increment(ref checkpoints)==1) throw new IOException("Controlled scope checkpoint failure.");
                    File.WriteAllText(Path.Combine(directory,"saved-admission.json"),new JavaScriptSerializer().Serialize(record));
                };
                var runtime=new NativeOwnershipRuntime(p=>p.Id==alpha.Id ? binding : p.Id==beta.Id ? targetBinding : null,(p,b)=>new EmptyReader());
                Throws(()=>runtime.VerifyIdle(alpha,directory),"A startup binding without qualified harness proof cannot authorize handoff");
                Throws(()=>runtime.AdmissionSource(alpha,process.Id,directory,false),
                    "Native job membership alone cannot qualify a harness admission peer");
                binding.VerifyHarnessPeer=(pid,started)=>pid==process.Id && started==birth;
                binding.VerifyHarnessIdle=checkout=>File.Exists(Path.Combine(directory,"controlled-harness-idle"));
                Throws(()=>runtime.VerifyIdle(alpha,directory),"A logical idle callback without historical lifetime coverage cannot authorize handoff");
                binding.VerifyHistoricalKernelIdle=()=>true; // This fixture creates exactly one source generation.
                using(var broker=new CommandBroker(profiles,runtime.RequireReady,runtime.VerifyIdle,runtime.CompletionSource,runtime))
                {
                    if(!CommandBrokerClient.Status(profiles.Root).NativeTracking) throw new Exception("The native broker did not advertise its actual mode.");
                    Throws(()=>CommandBrokerClient.ReserveHarnessTurn(profiles.Root,alpha.Id,directory,"foreign-thread",Guid.NewGuid().ToString("N")),
                        "An outside process cannot reserve work through another account's native connection");
                    Throws(()=>CommandBrokerClient.ReserveHarnessThread(profiles.Root,alpha.Id,directory,Guid.NewGuid().ToString("N")),
                        "An outside process cannot reserve new-chat startup through another account's native connection");
                    Assert(new OwnershipCoordinator(profiles.Root).Read().Leases.Count==0,
                        "Rejected harness peers cannot claim a physical checkout");
                    var sourcePath=Path.Combine(directory,"scope.json");
                    File.WriteAllText(sourcePath+".pending",new JavaScriptSerializer().Serialize(fence.Export()));
                    File.Move(sourcePath+".pending",sourcePath);
                    if(!process.WaitForExit(18000) || process.ExitCode!=0)
                        throw new Exception(File.Exists(Path.Combine(directory,"failure.txt")) ? File.ReadAllText(Path.Combine(directory,"failure.txt")) : "Native broker fixture did not finish normally.");
                    var report=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(directory,"result.json")));
                    if(!File.Exists(Path.Combine(directory,"saved-admission.json"))) throw new Exception("No persistent admission source was written.");
                    return (int)report["checks"]+checks;
                }
            }
        }
        }
        finally
        {
            File.WriteAllText(Path.Combine(targetDirectory,"release"),"");
            var target=targetSessions.GetBinding(beta);
            if(target!=null) using(var process=Process.GetProcessById(target.Fence.Export().RootPid)) process.WaitForExit(8000);
            targetSessions.Dispose();
        }
    }
}
