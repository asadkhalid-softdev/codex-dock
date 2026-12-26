using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using CodexDock;

internal static class CommandReconciliationTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static AppServerTurnReader Reader(string mode)
    {return new AppServerTurnReader(()=>new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--metadata-server "+mode),3000);}
    private static ActivitySet Commands(params string[] ids)
    {return new ActivitySet {Commands=new HashSet<string>(ids.Select(id=>"session|turn|"+id))};}
    private sealed class ExactReader : IActivityCompletionReader
    {
        public ActivitySet Seen;
        public ActivitySet ReadActivity(ActivitySet request,CancellationToken cancellation)
        {Seen=request;return new ActivitySet {Commands=new HashSet<string>(request.Commands)};}
    }
    private sealed class MutatingReader : IActivityCompletionReader
    {
        public ActivitySet ReadActivity(ActivitySet request,CancellationToken cancellation)
        {request.Commands.Add("session|turn|not-requested");return request;}
    }
    public static int Run(string root)
    {
        checks=0;
        var response=Reader("good").ReadActivity(Commands("done","failed","declined","active","missing"),CancellationToken.None);
        Assert(response.Commands.SetEquals(Commands("done","failed","declined").Commands) && response.Turns.Count==0,"Exact command metadata distinguishes terminal, active, and missing records");
        foreach(var mode in new[]{"tool-schema","tool-turn","tool-id","tool-kind","tool-status","tool-duplicate","tool-large"})
            Throws(()=>Reader(mode).ReadActivity(Commands("done"),CancellationToken.None),"Unverified command metadata fails closed: "+mode);
        Assert(Reader("tool-error").ReadActivity(Commands("done"),CancellationToken.None).Commands.Count==0,"Saved-item errors cannot declare command completion");
        var large=Commands(Enumerable.Range(0,201).Select(i=>"done"+i).ToArray());
        Assert(Reader("good").ReadActivity(large,CancellationToken.None).Commands.SetEquals(large.Commands),"Exact item reads are split into batches of at most 100 IDs");
        Throws(()=>Reader("good").ReadActivity(Commands("bad|identity"),CancellationToken.None),"Malformed command identities are rejected before metadata I/O");
        var folder=Path.Combine(root,"command-reconcile-workspace");Directory.CreateDirectory(folder);
        var profiles=new ProfileStore(Path.Combine(root,"command-reconcile-state"));var alpha=profiles.Add("Alpha");var beta=profiles.Add("Beta");
        var coordinator=new OwnershipCoordinator(profiles.Root);
        var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
        using(var own=Process.GetCurrentProcess())
        using(var shell=Process.Start(new ProcessStartInfo(executable,"--monitor-child") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true}))
        using(var group=ProcessGroup.Create(null))
        {
            var task=coordinator.ReserveCommand(alpha.Id,folder,"session","turn","done","Write-Output sample",own.Id,own.StartTime.ToUniversalTime().Ticks);
            var proof=Commands("done");
            try
            {
                Assert(!coordinator.ReconcileCompletedActivity(coordinator.Read().Revision,alpha.Id,proof,()=>true),"Terminal tool metadata cannot clear a pending reservation");
                group.Add(shell);
                var reference=new TaskJobReference {HolderPid=own.Id,HolderStartedUtcTicks=own.StartTime.ToUniversalTime().Ticks,
                    Handle=group.KeepAliveIn(own.Id,own.StartTime.ToUniversalTime().Ticks),ShellPid=shell.Id,ShellStartedUtcTicks=shell.StartTime.ToUniversalTime().Ticks};
                coordinator.RecordCommandTracking(task.Id,reference);
                Assert(!coordinator.ReconcileCompletedActivity(coordinator.Read().Revision,alpha.Id,proof,()=>true),"Terminal tool metadata cannot clear an enrolled active native job");
                coordinator.BeforeTool(alpha.Id,folder,"session","turn","approval:Bash");
                coordinator.BeforeTool(alpha.Id,folder,"session","turn","other-tool");
                coordinator.ChildActivity(alpha.Id,"session","turn","agent",true);
                coordinator.BeginTurn(alpha.Id,folder,"another-session","turn");
                coordinator.EndTurn(alpha.Id,"session","turn",true);
                shell.StandardInput.Close();if(!shell.WaitForExit(3000)) throw new Exception("Test command did not finish.");
                Assert(!coordinator.ReconcileCompletedActivity(coordinator.Read().Revision,alpha.Id,proof,()=>true),"Unpersisted native emptiness is insufficient to clear a tool");
                coordinator.ProveCommandEmpty(task.Id);coordinator.ReleaseCommandReference(task.Id);
                var before=coordinator.Read();
                Assert(!coordinator.ReconcileCompletedActivity(before.Revision,beta.Id,proof,()=>true),"Another account cannot reconcile this completed tool");
                Assert(!coordinator.ReconcileCompletedActivity(before.Revision,alpha.Id,proof,()=>false),"Changed source identity cannot reconcile a completed tool");
                coordinator.RequestHandoff(folder,alpha.Id,beta.Id);
                Assert(!coordinator.ReconcileCompletedActivity(before.Revision,alpha.Id,proof,()=>true),"Intervening ownership activity rejects stale tool metadata");
                before=coordinator.Read();
                Assert(coordinator.ReconcileCompletedActivity(before.Revision,alpha.Id,proof,()=>true),"Exact terminal metadata plus persisted native-empty proof clears its command marker");
                var after=coordinator.Read();var lease=after.Leases.Single();
                Assert(!lease.Tools.Contains(task.ToolKey) && lease.Tools.Contains("session|turn|approval:Bash") && lease.Tools.Contains("session|turn|other-tool") &&
                    lease.Turns.Contains("another-session|turn") && lease.Children.Count==1 && lease.Uncertain && lease.Owner==alpha.Id && lease.PendingTarget==beta.Id && after.CommandTasks.Single().State=="released",
                    "Command reconciliation preserves other tools, approvals, turns, child agents, uncertainty, pending target, and ownership");
                Throws(()=>coordinator.CompleteHandoff(folder,beta.Id,()=>true),"Independent activity still blocks handoff after exact tool reconciliation");
                // Re-add this exact stale marker without a model-turn marker:
                // scheduling must work even when only a completed tool remains.
                var cleanProfiles=new ProfileStore(Path.Combine(root,"tool-only-state"));var account=cleanProfiles.Add("Fixture");
                var clean=new OwnershipCoordinator(cleanProfiles.Root);
                var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                var saved=json.Deserialize<OwnershipState>(json.Serialize(after));
                saved.Leases.Single().Owner=account.Id;saved.Leases.Single().PendingTarget=null;saved.Leases.Single().Uncertain=false;
                saved.Leases.Single().Turns.Clear();saved.Leases.Single().Children.Clear();saved.Leases.Single().Tools=new List<string>{task.ToolKey};saved.CommandTasks.Single().Account=account.Id;
                File.WriteAllText(Path.Combine(cleanProfiles.Root,"ownership.json"),json.Serialize(saved));
                using(var bad=new TurnReconciler(clean,cleanProfiles,p=>new TurnCompletionSource {Reader=new MutatingReader(),StillCurrent=()=>true}))
                {
                    var watch=Stopwatch.StartNew();bad.Tick();
                    while(bad.IsReading && watch.ElapsedMilliseconds<3000) {Thread.Sleep(10);bad.Tick();}
                    Assert(bad.Diagnostic!=null && clean.Read().Leases.Single().Tools.Contains(task.ToolKey),"A reader cannot mutate the request to authorize unexpected completion keys");
                }
                var reader=new ExactReader();
                using(var reconciler=new TurnReconciler(clean,cleanProfiles,p=>new TurnCompletionSource {Reader=reader,StillCurrent=()=>true}))
                {
                    var watch=Stopwatch.StartNew();
                    while(clean.Read().Leases.Single().Tools.Count>0 && watch.ElapsedMilliseconds<3000) {reconciler.Tick();Thread.Sleep(10);}
                    Assert(reader.Seen!=null && reader.Seen.Turns.Count==0 && reader.Seen.Commands.SetEquals(proof.Commands) && clean.Read().Leases.Single().Tools.Count==0,"Background scheduling reconciles a tool even after all model-turn markers were removed");
                }
            }
            finally
            {
                if(!shell.HasExited) {shell.StandardInput.Close();if(!shell.WaitForExit(3000)) {shell.Kill();shell.WaitForExit(3000);}}
                try {if(coordinator.Read().CommandTasks.Single().State=="tracking") coordinator.ProveCommandEmpty(task.Id);coordinator.ReleaseCommandReference(task.Id);}catch(Exception) {}
            }
        }
        return checks;
    }
}
