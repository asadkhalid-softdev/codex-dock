using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class TurnReconciliationTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static AppServerTurnReader Reader(string mode,int timeout=3000)
    {
        return new AppServerTurnReader(()=>new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--metadata-server "+mode),timeout);
    }
    internal static int Server(string mode)
    {
        var json=new JavaScriptSerializer();string line;
        while((line=Console.ReadLine())!=null)
        {
            var request=json.Deserialize<Dictionary<string,object>>(line);object id;
            if(!request.TryGetValue("id",out id)) continue;
            var method=(string)request["method"];
            if(mode=="timeout") {Thread.Sleep(5000);return 0;}
            if(mode=="eof") return 0;
            if(method=="initialize") {Console.WriteLine(json.Serialize(new {id=id,result=new {}}));continue;}
            if(method=="thread/items/read")
            {
                var commandParams=(Dictionary<string,object>)request["params"];
                var ids=((System.Collections.IList)commandParams["itemIds"]).Cast<string>().ToList();
                if(ids.Count<1 || ids.Count>100) return 4;
                if(mode=="tool-error") {Console.WriteLine(json.Serialize(new {id=id,error=new {code=-32000,message="Do not expose command output"}}));continue;}
                if(mode=="tool-schema") {Console.WriteLine(json.Serialize(new {id=id,result=new {data="invalid"}}));continue;}
                var entries=ids.Where(i=>i!="missing").Select(i=>new {turnId=mode=="tool-turn" ? "another-turn" : (string)commandParams["turnId"],
                    item=new {id=mode=="tool-id" ? "not-requested" : i,type=mode=="tool-kind" ? "agentMessage" : "commandExecution",
                        status=mode=="tool-status" ? "unknownState" : i=="active" ? "inProgress" : i=="failed" ? "failed" : i=="declined" ? "declined" : "completed",
                        command="SENSITIVE_COMMAND_NOT_FOR_DIAGNOSTICS",aggregatedOutput=mode=="tool-large" ? new string('x',5*1024*1024) : "SENSITIVE_OUTPUT_NOT_FOR_DIAGNOSTICS"}}).ToList();
                if(mode=="tool-duplicate" && entries.Count>0) entries.Add(entries[0]);
                Console.WriteLine(json.Serialize(new {id=id,result=new {data=entries}}));continue;
            }
            if(method!="thread/turns/list") return 2;
            var parameters=(Dictionary<string,object>)request["params"];
            if((string)parameters["itemsView"]!="notLoaded" || (string)parameters["sortDirection"]!="desc" || (int)parameters["limit"]!=100) return 3;
            if(mode=="error") {Console.WriteLine(json.Serialize(new {id=id,error=new {code=-32000,message="Do not expose backend content"}}));continue;}
            if(mode=="schema") {Console.WriteLine(json.Serialize(new {id=id,result=new {data="invalid"}}));continue;}
            var cursor=parameters["cursor"] as string;
            var rows=cursor==null ? new[]{new {id="done",status=mode=="unknown" ? "newState" : "completed"},new {id="active",status="inProgress"}} :
                new[]{new {id=mode=="duplicate" ? "done" : "interrupted",status="interrupted"},new {id="failed",status="failed"}};
            Console.WriteLine(json.Serialize(new {id=mode=="identity" ? 90 : (int)id,result=new {data=rows,nextCursor=cursor==null || mode=="cursor" ? "next" : null}}));
        }
        return 0;
    }
    private sealed class DelayedReader : IActivityCompletionReader
    {
        public readonly ManualResetEventSlim Started=new ManualResetEventSlim();
        public readonly ManualResetEventSlim Release=new ManualResetEventSlim();
        public ActivitySet ReadActivity(ActivitySet request,CancellationToken cancellation)
        {Started.Set();Release.Wait(cancellation);return new ActivitySet {Turns=new HashSet<string>(request.Turns),Commands=new HashSet<string>(request.Commands)};}
    }
    private sealed class UnavailableReader : IActivityCompletionReader
    {
        public ActivitySet ReadActivity(ActivitySet request,CancellationToken cancellation)
        {return new ActivitySet {UnavailableTurns=new HashSet<string>(request.Turns)};}
    }
    private static void Pump(TurnReconciler reconciler,Func<bool> done)
    {
        var clock=Stopwatch.StartNew();
        do {reconciler.Tick();if(done()) return;Thread.Sleep(10);}while(clock.ElapsedMilliseconds<3000);
        throw new Exception("Turn reconciliation did not finish.");
    }
    public static int Run(string root)
    {
        checks=0;
        var requested=new[]{"session|done","session|active","session|interrupted","session|failed","session|missing"};
        var terminal=Reader("good").Read(requested,CancellationToken.None);
        Assert(terminal.SetEquals(new[]{"session|done","session|interrupted","session|failed"}),"Typed paginated metadata admits exact terminal statuses and retains active/missing turns");
        var observed=Reader("good").ReadActivity(new ActivitySet {Turns=new HashSet<string>(requested)},CancellationToken.None);
        Assert(observed.UnavailableTurns.SetEquals(new[]{"session|missing"}),"Missing metadata is distinguished from a known active turn without inventing completion");
        Assert(Reader("error").ReadActivity(new ActivitySet {Turns=new HashSet<string>(requested)},CancellationToken.None).UnavailableTurns.SetEquals(requested),
            "An unavailable session exposes its exact unresolved model markers");
        foreach(var mode in new[]{"unknown","schema","eof","identity","duplicate","cursor"})
            Throws(()=>Reader(mode).Read(requested,CancellationToken.None),"Unverified metadata fails closed: "+mode);
        Assert(Reader("error").Read(requested,CancellationToken.None).Count==0,"A backend session-read error supplies no terminal proof");
        var watch=Stopwatch.StartNew();
        Throws(()=>Reader("timeout",250).Read(requested,CancellationToken.None),"Metadata read times out without waiting for a stuck backend");
        Assert(watch.ElapsedMilliseconds<2500,"Timeout stops only the owned diagnostic connection promptly");
        using(var cancel=new CancellationTokenSource())
        {cancel.Cancel();Throws(()=>Reader("good").Read(requested,cancel.Token),"Cancelled metadata cannot supply completion proof");}
        var folder=Path.Combine(root,"reconcile-workspace");Directory.CreateDirectory(folder);
        var profiles=new ProfileStore(Path.Combine(root,"turn-reconciliation"));var alpha=profiles.Add("Alpha");var beta=profiles.Add("Beta");
        var coordinator=new OwnershipCoordinator(profiles.Root);
        coordinator.BeginTurn(alpha.Id,folder,"session","done");
        coordinator.BeforeTool(alpha.Id,folder,"session","done","approval:Bash");
        coordinator.ChildActivity(alpha.Id,"session","done","child",true);
        var command=coordinator.ReserveCommand(alpha.Id,folder,"session","done","tool","Write-Output hello");
        coordinator.RequestHandoff(folder,alpha.Id,beta.Id);
        var snapshot=coordinator.Read();
        Assert(!coordinator.ReconcileTerminalTurns(snapshot.Revision,alpha.Id,new[]{"session|done"},()=>false),"Changed source identity cannot clear a turn");
        Assert(!coordinator.ReconcileTerminalTurns(snapshot.Revision,beta.Id,new[]{"session|done"},()=>true),"Metadata cannot clear another account's turn");
        coordinator.CancelHandoff(folder,alpha.Id);
        Assert(!coordinator.ReconcileTerminalTurns(snapshot.Revision,alpha.Id,new[]{"session|done"},()=>true),"A changed ledger revision rejects stale metadata");
        snapshot=coordinator.Read();
        Assert(coordinator.ReconcileTerminalTurns(snapshot.Revision,alpha.Id,new[]{"session|done"},()=>true),"Exact terminal proof clears only the recorded model-turn barrier");
        var after=coordinator.Read();var lease=after.Leases.Single();
        Assert(lease.Turns.Count==0 && lease.Tools.SequenceEqual(snapshot.Leases.Single().Tools) && lease.Children.Count==1 && lease.Owner==alpha.Id && after.CommandTasks.Single().Id==command.Id && after.CommandTasks.Single().State=="pending","Terminal evidence preserves approval, child, pending command, and owner barriers");
        coordinator.RequestHandoff(folder,alpha.Id,beta.Id);
        Throws(()=>coordinator.CompleteHandoff(folder,beta.Id,()=>true),"Terminal model state alone cannot transfer a checkout with other work");
        var asyncFolder=Path.Combine(root,"another-reconcile-folder");Directory.CreateDirectory(asyncFolder);
        coordinator.BeginTurn(alpha.Id,asyncFolder,"async","turn");
        using(var reconciler=new TurnReconciler(coordinator,profiles,p=>new TurnCompletionSource {Reader=new UnavailableReader(),StillCurrent=()=>true}))
        {
            Pump(reconciler,()=>!reconciler.IsReading);
            Assert(reconciler.Diagnostic!=null && reconciler.Diagnostic.Contains("no available completion metadata") && coordinator.Read().Leases.Any(l=>l.Turns.Contains("async|turn")),
                "Unavailable model metadata shows the handoff blocker while preserving recorded activity and ownership");
        }
        var delayed=new DelayedReader();
        using(var reconciler=new TurnReconciler(coordinator,profiles,p=>new TurnCompletionSource {Reader=delayed,StillCurrent=()=>true}))
        {
            watch.Restart();reconciler.Tick();
            Assert(watch.ElapsedMilliseconds<500 && delayed.Started.Wait(1000),"Slow metadata runs outside the broker loop");
            coordinator.EndSession(alpha.Id,"unrelated");
            delayed.Release.Set();
            Pump(reconciler,()=>!reconciler.IsReading);
            Assert(coordinator.Read().Leases.Any(l=>l.Turns.Contains("async|turn")),"Late completion cannot erase a turn after intervening lifecycle activity");
        }
        var immediate=new DelayedReader();immediate.Release.Set();
        using(var reconciler=new TurnReconciler(coordinator,profiles,p=>new TurnCompletionSource {Reader=immediate,StillCurrent=()=>true}))
        {
            Pump(reconciler,()=>coordinator.Read().Leases.All(l=>l.Turns.Count==0));
            Assert(coordinator.Read().Leases.All(l=>l.Turns.Count==0),"Background reconciliation commits fresh terminal evidence");
        }
        var brokerProfiles=new ProfileStore(Path.Combine(root,"turn-broker"));var brokerAccount=brokerProfiles.Add("Fixture");
        var brokerCoordinator=new OwnershipCoordinator(brokerProfiles.Root);brokerCoordinator.BeginTurn(brokerAccount.Id,folder,"session","done");
        var brokerReader=new DelayedReader();
        using(var broker=new CommandBroker(brokerProfiles,p=>{},null,
            p=>new TurnCompletionSource {Reader=brokerReader,StillCurrent=()=>true}))
        {
            Assert(brokerReader.Started.Wait(2000),"Broker starts background terminal reconciliation");
            watch.Restart();var status=CommandBrokerClient.Status(brokerProfiles.Root);
            Assert(status.State.Leases.Single().Turns.Count==1 && watch.ElapsedMilliseconds<1500,"Broker IPC remains responsive while metadata is blocked");
            brokerReader.Release.Set();
            watch.Restart();
            while(brokerCoordinator.Read().Leases.Single().Turns.Count>0 && watch.ElapsedMilliseconds<3000) Thread.Sleep(20);
            Assert(brokerCoordinator.Read().Leases.Single().Turns.Count==0,"Broker applies fresh completion on its dispatch loop");
        }
        return checks;
    }
}
