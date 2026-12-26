using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessThreadCreationTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static void Until(Func<bool> done,string reason)
    {var clock=Stopwatch.StartNew();while(!done()) {if(clock.ElapsedMilliseconds>5000) throw new Exception(reason);Thread.Sleep(5);}}
    private static void Send(HarnessLineObserver observer,object message)
    {var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(message)+"\n");observer.Feed(bytes,bytes.Length);}
    private static HarnessActivity Initialized()
    {var state=new HarnessActivity();state.Observe(true,"{\"id\":1,\"method\":\"initialize\"}");state.Observe(false,"{\"id\":1,\"result\":{}}");return state;}
    private static NativeFenceRecord Source()
    {return new NativeFenceRecord {Schema=1,ProfileId="alpha",Generation=Guid.NewGuid().ToString("N"),RuntimeStamp="controlled-runtime",RootPid=123,RootBirth=456,AdmissionClosedAtCreation=true};}
    private static byte[] Pump(HarnessFrontendGate gate,object message,MemoryStream native)
    {
        var wire=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(message)+"\n");
        using(var input=new MemoryStream(wire)) using(var errors=new MemoryStream())
        {gate.Pump(input,bytes=>native.WriteAsync(bytes.Array,bytes.Offset,bytes.Count),bytes=>errors.WriteAsync(bytes,0,bytes.Length)).GetAwaiter().GetResult();return errors.ToArray();}
    }
    private static object Created(string thread,string cwd)
    {return new {method="thread/started",@params=new {thread=new {id=thread,cwd=cwd,status=new {type="idle"}}}};}
    private static object Reply(string thread,string cwd)
    {return new {id=2,result=new {cwd=cwd,thread=new {id=thread,cwd=cwd,status=new {type="idle"}}}};}
    public static int Run(string root)
    {
        checks=0;
        var cwd=Path.Combine(root,"creation-workspace");Directory.CreateDirectory(cwd);
        foreach(var replyFirst in new[]{true,false})
        {
            var registry=Path.Combine(root,"creation-order-"+replyFirst);var coordinator=new OwnershipCoordinator(registry);var state=Initialized();var source=Source();
            using(var sent=new MemoryStream())
            using(var binder=new HarnessTurnBinder("alpha",state,r=>{
                Assert(sent.Length==0 || r.Method=="turn/start","No startup bytes precede durable checkout reservation");
                return r.Method=="thread/start" ? coordinator.ReserveHarnessThread("alpha",r.WorkingDirectory,r.RequestId,source,()=>true) :
                    coordinator.ReserveHarnessTurn("alpha",r.WorkingDirectory,r.ThreadId,r.RequestId,source,()=>true);
            },(r,t)=>coordinator.BindHarnessTurn(r,t,()=>true),(r,t)=>coordinator.CompleteHarnessTurn(r,t,()=>true),
                created:(r,t,folder)=>coordinator.BindHarnessThread(r,t,folder,()=>true)))
            {
                var observer=new HarnessLineObserver(state,false,binder.ObserveNative);
                try
                {
                    var gate=binder.CreateGate();var start=new {id=2,method="thread/start",@params=new {cwd=cwd,developerInstructions="PRIVATE_INSTRUCTIONS"}};
                    Assert(Pump(gate,start,sent).Length==0 && sent.Length>0,"The configured new-chat path forwards startup after provisional reservation");
                    var receipt=coordinator.Read().HarnessAdmissions.Single();
                    Assert(receipt.ThreadId==null && receipt.CreatedThreadId==null && receipt.Pending && coordinator.Read().Schema==6,
                        "A schema-six provisional creation has no invented native thread or turn identity");
                    Assert(new OwnershipCoordinator(registry).Read().Leases.Single().Turns.Single()==receipt.BarrierKey,
                        "A coordinator restart preserves an unconfirmed new-chat barrier");
                    coordinator.RequestHandoff(cwd,"alpha","beta");
                    Throws(()=>coordinator.CompleteHandoff(cwd,"beta",()=>true),"An unconfirmed new-chat request blocks checkout handoff even before it has a native thread ID");
                    using(var reconciler=new TurnReconciler(coordinator,new ProfileStore(registry),p=>{throw new Exception("A provisional creation is not a saved native turn.");}))
                    {reconciler.Tick();Assert(!reconciler.IsReading && reconciler.Diagnostic!=null,"A provisional creation is diagnosed without submitting a fabricated chat or turn to history reconciliation");}
                    if(replyFirst) Send(observer,Reply("new-thread",cwd));else Send(observer,Created("new-thread",cwd));
                    Assert(coordinator.Read().HarnessAdmissions.Single().CreatedThreadId==null && coordinator.Read().Leases.Single().Turns.Contains(receipt.BarrierKey),
                        "Either a reply or thread-start event alone leaves startup unresolved");
                    if(replyFirst) Send(observer,Created("new-thread",cwd));else Send(observer,Reply("new-thread",cwd));
                    Until(()=>binder.Read().Pending.Length==0,"Created-chat metadata did not finish");
                    Assert(coordinator.Read().HarnessAdmissions.Single().CreatedThreadId=="new-thread" && coordinator.Read().Leases.Single().Turns.Count==0 &&
                        state.Read().Threads.Single().WorkspaceKnown && !state.Read().ObservationLost,"Both event orders bind the actual new chat and its effective workspace without a fictitious model turn");
                    using(var reconciler=new TurnReconciler(coordinator,new ProfileStore(registry),p=>{throw new Exception("Completed creation requires no model history read.");}))
                    {reconciler.Tick();Assert(!reconciler.IsReading && reconciler.Diagnostic==null,"A confirmed creation no longer appears as an unverified model-start request");}
                    var createdReceipt=coordinator.Read().HarnessAdmissions.Single();
                    Throws(()=>coordinator.BindHarnessTurn(receipt,"fake-model",()=>true),"A provisional creation cannot be reused as model admission");
                    Throws(()=>coordinator.BindHarnessThread(receipt,"another-thread",cwd,()=>true),"A confirmed creation cannot be rebound to another native chat");
                    Assert(!new JavaScriptSerializer().Serialize(coordinator.Read()).Contains("PRIVATE_INSTRUCTIONS"),"Creation admission stores no native instructions or input payload");
                    if(replyFirst)
                    {
                        coordinator.CancelHandoff(cwd,"alpha");
                        var errors=Pump(gate,new {id=3,method="turn/start",@params=new {threadId="new-thread",input=new[]{new {type="text",text="PRIVATE_PROMPT"}}}},sent);
                        Assert(errors.Length==0 && coordinator.Read().HarnessAdmissions.Count==2,
                            "The first real turn uses its new native chat and confirmed workspace through ordinary model admission");
                        Send(observer,new {id=3,result=new {turn=new {id="first-turn"}}});
                        Send(observer,new {method="turn/started",@params=new {threadId="new-thread",turn=new {id="first-turn"}}});
                        Send(observer,new {method="turn/completed",@params=new {threadId="new-thread",turn=new {id="first-turn"}}});
                        Until(()=>binder.Read().Pending.Length==0,"The first turn of the new chat did not complete");
                    }
                    coordinator.RequestHandoff(cwd,"alpha","beta");coordinator.CompleteHandoff(cwd,"beta",()=>true);
                    coordinator.BindHarnessThread(receipt,"new-thread",cwd,()=>true);
                    Assert(coordinator.Read().Leases.Single().Owner=="beta" && coordinator.Read().Leases.Single().Turns.Count==0,
                        "Replaying successful creation metadata after handoff cannot reclaim ownership or resurrect a startup barrier");
                }
                finally {observer.End();}
            }
        }
        var unknown=new OwnershipCoordinator(Path.Combine(root,"creation-unknown"));var unknownState=Initialized();var unknownSource=Source();
        using(var sent=new MemoryStream())
        using(var binder=new HarnessTurnBinder("alpha",unknownState,r=>unknown.ReserveHarnessThread("alpha",cwd,r.RequestId,unknownSource,()=>true),
            (r,t)=>{},(r,t)=>{},created:(r,t,folder)=>unknown.BindHarnessThread(r,t,folder,()=>true)))
        {
            var observer=new HarnessLineObserver(unknownState,false,binder.ObserveNative);
            try
            {
                Pump(binder.CreateGate(),new {id=2,method="thread/start",@params=new {cwd=cwd}},sent);
                Send(observer,new {id=2,error=new {message="PRIVATE_NATIVE_ERROR"}});
                Assert(binder.Read().Pending.Single().Stage=="UnverifiedReply" && unknown.Read().Leases.Single().Turns.Count==1,
                    "A failed creation preserves its durable provisional barrier and reports the unknown outcome");
            }
            finally {observer.End();}
        }
        var unexpected=new OwnershipCoordinator(Path.Combine(root,"creation-autonomous"));var autonomous=Initialized();var autoSource=Source();
        using(var sent=new MemoryStream())
        using(var binder=new HarnessTurnBinder("alpha",autonomous,r=>unexpected.ReserveHarnessThread("alpha",cwd,r.RequestId,autoSource,()=>true),
            (r,t)=>{},(r,t)=>{},created:(r,t,folder)=>unexpected.BindHarnessThread(r,t,folder,()=>true)))
        {
            var observer=new HarnessLineObserver(autonomous,false,binder.ObserveNative);
            try
            {
                Pump(binder.CreateGate(),new {id=2,method="thread/start",@params=new {cwd=cwd}},sent);
                Send(observer,new {method="turn/started",@params=new {threadId="new-thread",turn=new {id="unadmitted-turn"}}});
                Send(observer,Reply("new-thread",cwd));Send(observer,Created("new-thread",cwd));
                Assert(autonomous.Read().LossReasons.Contains("UnadmittedTurn") && unexpected.Read().Leases.Single().Turns.Count==1,
                    "Unexpected model work during startup loses coverage and cannot be legitimized by a creation-only reservation");
            }
            finally {observer.End();}
        }
        var lostAck=new OwnershipCoordinator(Path.Combine(root,"creation-lost-ack"));var retryState=Initialized();var retrySource=Source();var reserves=0;var commits=0;
        using(var sent=new MemoryStream())
        using(var binder=new HarnessTurnBinder("alpha",retryState,r=>{reserves++;return lostAck.ReserveHarnessThread("alpha",cwd,r.RequestId,retrySource,()=>true);},
            (r,t)=>{},(r,t)=>{},created:(r,t,folder)=>{lostAck.BindHarnessThread(r,t,folder,()=>true);if(Interlocked.Increment(ref commits)==1) throw new IOException("Controlled lost creation acknowledgment.");}))
        {
            var observer=new HarnessLineObserver(retryState,false,binder.ObserveNative);
            try
            {
                Pump(binder.CreateGate(),new {id=2,method="thread/start",@params=new {cwd=cwd}},sent);var forwarded=sent.Length;
                Send(observer,Reply("new-thread",cwd));Send(observer,Created("new-thread",cwd));
                Until(()=>binder.Read().Diagnostic!=null,"Lost creation acknowledgment did not preserve pending metadata");
                binder.Reconcile();Until(()=>binder.Read().Pending.Length==0,"Creation metadata did not reconcile after reconnect");
                Assert(reserves==1 && commits==2 && sent.Length==forwarded && lostAck.Read().HarnessAdmissions.Single().CreatedThreadId=="new-thread",
                    "A lost creation acknowledgment retries only idempotent metadata, never native startup or checkout reservation");
            }
            finally {observer.End();}
        }
        var migrationRoot=Path.Combine(root,"creation-schema-five");var previous=new OwnershipCoordinator(migrationRoot);var oldSource=Source();
        var pendingModel=previous.ReserveHarnessTurn("alpha",cwd,"old-model-thread",Guid.NewGuid().ToString("N"),oldSource,()=>true);
        var oldState=previous.Read();oldState.Schema=5;
        File.WriteAllText(Path.Combine(migrationRoot,"ownership.json"),new JavaScriptSerializer().Serialize(oldState));
        var migrated=new OwnershipCoordinator(migrationRoot).Read();
        Assert(migrated.Schema==6 && migrated.HarnessAdmissions.Single().SameRequest(pendingModel) && migrated.Leases.Single().Turns.Single()==pendingModel.BarrierKey,
            "Schema-five pending model admissions migrate without clearing their owner, identity or barrier");
        return checks;
    }
}
