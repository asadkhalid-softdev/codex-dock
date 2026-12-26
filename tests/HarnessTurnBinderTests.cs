using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessTurnBinderTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static void Until(Func<bool> done,string label)
    {var clock=Stopwatch.StartNew();while(!done()) {if(clock.ElapsedMilliseconds>5000) throw new Exception(label);Thread.Sleep(5);}}
    private static HarnessActivity Initialized()
    {var state=new HarnessActivity();state.Observe(true,"{\"id\":1,\"method\":\"initialize\"}");state.Observe(false,"{\"id\":1,\"result\":{}}");return state;}
    private static NativeFenceRecord Source()
    {return new NativeFenceRecord {Schema=1,ProfileId="alpha",Generation=Guid.NewGuid().ToString("N"),RuntimeStamp="controlled-runtime",RootPid=123,RootBirth=456,AdmissionClosedAtCreation=true,SealedBeforeFirstTool=true};}
    private static void Send(HarnessLineObserver observer,object message)
    {var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(message)+"\n");observer.Feed(bytes,bytes.Length);}
    private static void Start(HarnessFrontendGate gate,int rpc,string thread,MemoryStream sent)
    {
        var wire=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {id=rpc,method="turn/start",@params=new {threadId=thread,input=new[]{new {type="text",text="PRIVATE_PROMPT"}}}})+"\n");
        using(var input=new MemoryStream(wire)) gate.Pump(input,bytes=>sent.WriteAsync(bytes.Array,bytes.Offset,bytes.Count),error=>{throw new Exception("Unexpected local denial: "+Encoding.UTF8.GetString(error));}).GetAwaiter().GetResult();
    }
    private static object Started(string thread,string turn) {return new {method="turn/started",@params=new {threadId=thread,turn=new {id=turn}}};}
    private static object Ended(string thread,string turn) {return new {method="turn/completed",@params=new {threadId=thread,turn=new {id=turn}}};}
    private static object Reply(int rpc,string turn) {return new {id=rpc,result=new {turn=new {id=turn}}};}
    public static int Run(string root)
    {
        checks=0;
        var cwd=Path.Combine(root,"binding-workspace");Directory.CreateDirectory(cwd);
        foreach(var replyFirst in new[]{true,false})
        {
            var coordinator=new OwnershipCoordinator(Path.Combine(root,"binder-order-"+replyFirst));var state=Initialized();var source=Source();
            using(var binder=new HarnessTurnBinder("alpha",state,r=>coordinator.ReserveHarnessTurn("alpha",cwd,r.ThreadId,r.RequestId,source,()=>true),
                (r,t)=>coordinator.BindHarnessTurn(r,t,()=>true),(r,t)=>coordinator.CompleteHarnessTurn(r,t,()=>true)))
            using(var sent=new MemoryStream())
            {
                var observer=new HarnessLineObserver(state,false,binder.ObserveNative);
                try
                {
                    Start(binder.CreateGate(thread=>cwd),2,"thread",sent);var reserved=coordinator.Read().HarnessAdmissions.Single();
                    if(replyFirst)
                    {
                        Send(observer,Reply(2,"turn"));
                        Assert(coordinator.Read().Leases.Single().Turns.Single()==reserved.BarrierKey && binder.Read().Pending.Single().Stage=="AwaitingStart",
                            "A correlated start reply alone cannot clear or bind its pre-start barrier");
                        Send(observer,Started("thread","turn"));
                        Until(()=>coordinator.Read().HarnessAdmissions.Single().TurnId=="turn","Reply/start binding did not commit");
                        coordinator.BeforeNativeCommand("alpha",cwd,"thread","turn","running-command",source);
                        coordinator.BeforeTool("alpha",cwd,"thread","turn","approval:Bash");coordinator.ChildActivity("alpha","thread","turn","child",true);
                        coordinator.RequestHandoff(cwd,"alpha","beta");Send(observer,Ended("thread","turn"));
                        Until(()=>coordinator.Read().Leases.Single().Turns.Count==0,"Terminal model metadata did not commit");
                        var lease=coordinator.Read().Leases.Single();
                        Assert(lease.Owner=="alpha" && lease.PendingTarget=="beta" && lease.Tools.Count==2 && lease.Children.Count==1 && !coordinator.Read().NativeCommands.Single().Completed,
                            "Native model completion preserves the pending owner, command, approval and child barriers");
                        Throws(()=>coordinator.CompleteHandoff(cwd,"beta",()=>true),"Model completion cannot release remaining tool/approval/child activity");
                    }
                    else
                    {
                        Send(observer,Started("thread","turn"));Send(observer,Ended("thread","turn"));
                        Assert(coordinator.Read().Leases.Single().Turns.Single()==reserved.BarrierKey,"Start and completion before a matching reply do not guess which admission ran");
                        Send(observer,Reply(2,"turn"));
                        Until(()=>coordinator.Read().HarnessAdmissions.Single().TurnId=="turn" && coordinator.Read().Leases.Single().Turns.Count==0,"Out-of-order lifecycle did not reconcile");
                    }
                    Until(()=>binder.Read().Pending.Length==0,"Completed native binding remained pending");
                    Assert(!state.Read().ObservationLost && !new JavaScriptSerializer().Serialize(binder.Read()).Contains("PRIVATE_PROMPT"),
                        "Both reply/event orders reconcile without storing input text or losing stream confidence");
                }
                finally {observer.End();}
            }
        }
        var delayed=new OwnershipCoordinator(Path.Combine(root,"binder-delayed"));var delayedState=Initialized();var delayedSource=Source();
        using(var entered=new ManualResetEventSlim()) using(var release=new ManualResetEventSlim())
        using(var binder=new HarnessTurnBinder("alpha",delayedState,r=>delayed.ReserveHarnessTurn("alpha",cwd,r.ThreadId,r.RequestId,delayedSource,()=>true),
            (r,t)=>{entered.Set();if(!release.Wait(10000)) throw new Exception("Controlled binding wait timed out");delayed.BindHarnessTurn(r,t,()=>true);},
            (r,t)=>delayed.CompleteHarnessTurn(r,t,()=>true)))
        using(var sent=new MemoryStream())
        {
            var observer=new HarnessLineObserver(delayedState,false,binder.ObserveNative);
            try
            {
                Start(binder.CreateGate(thread=>cwd),2,"thread",sent);Send(observer,Started("thread","turn"));Send(observer,Reply(2,"turn"));
                Assert(entered.Wait(2000),"The controlled metadata commit is confirmed live");
                Send(observer,Ended("thread","turn"));
                Assert(!delayedState.Read().ObservationLost && delayed.Read().Leases.Single().Turns.Single().Contains("harness-admission:"),
                    "Blocked broker metadata I/O does not stall the native projection or discard its durable barrier");
                release.Set();Until(()=>binder.Read().Pending.Length==0,"Delayed model lifecycle did not finish");
                Assert(delayed.Read().Leases.Single().Turns.Count==0,"A delayed bind commits its already-observed terminal model separately");
            }
            finally {release.Set();observer.End();}
        }
        var reconnect=new OwnershipCoordinator(Path.Combine(root,"binder-reconnect"));var reconnectState=Initialized();var reconnectSource=Source();
        var reservations=0;var binds=0;var completions=0;
        using(var binder=new HarnessTurnBinder("alpha",reconnectState,r=>{reservations++;return reconnect.ReserveHarnessTurn("alpha",cwd,r.ThreadId,r.RequestId,reconnectSource,()=>true);},
            (r,t)=>{reconnect.BindHarnessTurn(r,t,()=>true);if(Interlocked.Increment(ref binds)==1) throw new IOException("Controlled lost bind acknowledgement");},
            (r,t)=>{reconnect.CompleteHarnessTurn(r,t,()=>true);if(Interlocked.Increment(ref completions)==1) throw new IOException("Controlled lost completion acknowledgement");}))
        using(var sent=new MemoryStream())
        {
            var observer=new HarnessLineObserver(reconnectState,false,binder.ObserveNative);
            try
            {
                Start(binder.CreateGate(thread=>cwd),2,"thread",sent);Send(observer,Started("thread","turn"));Send(observer,Reply(2,"turn"));Send(observer,Ended("thread","turn"));
                Until(()=>binder.Read().Diagnostic!=null && Volatile.Read(ref binds)==1,"Lost acknowledgement was not retained");
                Assert(reconnect.Read().Leases.Single().Turns.Single()=="thread|turn","An uncertain bind acknowledgement cannot remove the model marker");
                binder.Reconcile();Until(()=>Volatile.Read(ref completions)==1 && binder.Read().Diagnostic!=null,"Known terminal metadata did not retry after reconnect");
                Assert(binder.Read().Pending.Length==1 && reconnect.Read().Leases.Single().Turns.Count==0,"A lost terminal acknowledgement retains its metadata job without replaying execution");
                var revision=reconnect.Read().Revision;binder.Reconcile();Until(()=>binder.Read().Pending.Length==0,"Terminal acknowledgement retry did not settle");
                Assert(reconnect.Read().Revision==revision && reservations==1 && sent.ToArray().Count(value=>value==10)==1,
                    "Reconnect retries only idempotent metadata commits and never forwards or reserves the model request again");
            }
            finally {observer.End();}
        }
        var unknown=new OwnershipCoordinator(Path.Combine(root,"binder-unknown"));var unknownState=Initialized();var unknownSource=Source();
        using(var binder=new HarnessTurnBinder("alpha",unknownState,r=>unknown.ReserveHarnessTurn("alpha",cwd,r.ThreadId,r.RequestId,unknownSource,()=>true),
            (r,t)=>unknown.BindHarnessTurn(r,t,()=>true),(r,t)=>unknown.CompleteHarnessTurn(r,t,()=>true)))
        using(var sent=new MemoryStream())
        {
            var observer=new HarnessLineObserver(unknownState,false,binder.ObserveNative);
            try
            {
                Start(binder.CreateGate(thread=>cwd),2,"unknown-thread",sent);Send(observer,new {id=2,error=new {code=-32000,message="PRIVATE_NATIVE_ERROR"}});
                Assert(unknown.Read().Leases.Single().Turns.Single().Contains("harness-admission:") && binder.Read().Pending.Single().Stage=="UnverifiedReply",
                    "A native RPC error is not invented proof that no model execution happened");
                Start(binder.CreateGate(thread=>cwd),3,"other-thread",sent);Send(observer,Reply(3,"other-turn"));Send(observer,Started("other-thread","other-turn"));Send(observer,Ended("other-thread","other-turn"));
                Until(()=>binder.Read().Pending.Length==1,"Independent terminal model did not reconcile");
                Assert(binder.Read().Diagnostic!=null && binder.Read().Pending.Single().ThreadId=="unknown-thread" && !new JavaScriptSerializer().Serialize(binder.Read()).Contains("PRIVATE_NATIVE_ERROR"),
                    "Successful independent work cannot hide an unresolved native outcome or expose its error payload");
            }
            finally {observer.End();}
        }
        var mismatch=new OwnershipCoordinator(Path.Combine(root,"binder-mismatch"));var mismatchState=Initialized();var mismatchSource=Source();
        using(var binder=new HarnessTurnBinder("alpha",mismatchState,r=>mismatch.ReserveHarnessTurn("alpha",cwd,r.ThreadId,r.RequestId,mismatchSource,()=>true),
            (r,t)=>mismatch.BindHarnessTurn(r,t,()=>true),(r,t)=>mismatch.CompleteHarnessTurn(r,t,()=>true)))
        using(var sent=new MemoryStream())
        {
            var observer=new HarnessLineObserver(mismatchState,false,binder.ObserveNative);
            try
            {
                Start(binder.CreateGate(thread=>cwd),2,"thread",sent);Send(observer,Started("thread","actual-turn"));Send(observer,Reply(2,"different-turn"));Send(observer,Ended("thread","actual-turn"));
                Assert(mismatch.Read().Leases.Single().Turns.Single().Contains("harness-admission:") && binder.Read().Pending.Single().Stage=="AwaitingStart",
                    "Same-thread events cannot substitute for the exact turn returned by the correlated native request");
            }
            finally {observer.End();}
        }
        var stale=new OwnershipCoordinator(Path.Combine(root,"binder-stale"));var staleState=Initialized();var staleSource=Source();var sourceCurrent=true;
        using(var binder=new HarnessTurnBinder("alpha",staleState,r=>stale.ReserveHarnessTurn("alpha",cwd,r.ThreadId,r.RequestId,staleSource,()=>true),
            (r,t)=>stale.BindHarnessTurn(r,t,()=>sourceCurrent),(r,t)=>stale.CompleteHarnessTurn(r,t,()=>sourceCurrent)))
        using(var sent=new MemoryStream())
        {
            var observer=new HarnessLineObserver(staleState,false,binder.ObserveNative);
            try
            {
                Start(binder.CreateGate(thread=>cwd),2,"thread",sent);Send(observer,Started("thread","turn"));Send(observer,Reply(2,"turn"));
                Until(()=>binder.Read().Pending.Single().Stage=="ModelActive","Stale-source model did not bind first");
                sourceCurrent=false;Send(observer,Ended("thread","turn"));
                Until(()=>binder.Read().Diagnostic!=null,"Changed source did not preserve its failed terminal commit");
                Assert(stale.Read().Leases.Single().Turns.Single()=="thread|turn" && stale.Read().Leases.Single().Owner=="alpha",
                    "A terminal event cannot clear a bound model after its authenticated source identity changes");
            }
            finally {observer.End();}
        }
        var gapState=Initialized();var gapSource=Source();var gapCoordinator=new OwnershipCoordinator(Path.Combine(root,"binder-gap"));
        using(var binder=new HarnessTurnBinder("alpha",gapState,r=>gapCoordinator.ReserveHarnessTurn("alpha",cwd,r.ThreadId,r.RequestId,gapSource,()=>true),
            (r,t)=>gapCoordinator.BindHarnessTurn(r,t,()=>true),(r,t)=>gapCoordinator.CompleteHarnessTurn(r,t,()=>true)))
        {
            var observer=new HarnessLineObserver(gapState,false,binder.ObserveNative);
            try
            {
                binder.Reserve(new HarnessWorkRequest {Method="turn/start",RpcId=2,ThreadId="thread",WorkingDirectory=cwd,RequestId=Guid.NewGuid().ToString("N")});
                Send(observer,Started("thread","unforwarded-turn"));
                Assert(gapState.Read().LossReasons.Contains("UnadmittedTurn") && gapCoordinator.Read().Leases.Single().Turns.Single().Contains("harness-admission:"),
                    "An unforwarded reservation cannot legitimize an independently started native turn");
            }
            finally {observer.End();}
        }
        return checks;
    }
}
