using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessActiveTurnTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Until(Func<bool> done,string reason)
    {var clock=Stopwatch.StartNew();while(!done()) {if(clock.ElapsedMilliseconds>5000) throw new Exception(reason);Thread.Sleep(5);}}
    private static byte[] Wire(object message) {return Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(message)+"\n");}
    private static object Start(int id) {return new {id=id,method="turn/start",@params=new {threadId="thread",input=new[]{new {type="text",text="PRIVATE_INPUT"}}}};}
    private static object Steer(int id,string turn="turn") {return new {id=id,method="turn/steer",@params=new {threadId="thread",expectedTurnId=turn,input=new[]{new {type="text",text="PRIVATE_STEER"}}}};}
    private sealed class Fixture : IDisposable
    {
        public readonly HarnessActivity State=new HarnessActivity();
        public readonly OwnershipCoordinator Coordinator;
        public readonly string Cwd;
        public readonly MemoryStream Sent=new MemoryStream();
        public readonly List<HarnessWorkRequest> Requests=new List<HarnessWorkRequest>();
        public readonly HarnessTurnBinder Binder;
        public readonly HarnessFrontendGate Gate;
        private readonly HarnessLineObserver observer;
        public Fixture(string directory)
        {
            Cwd=Path.Combine(directory,"running-workspace");Directory.CreateDirectory(Cwd);
            Coordinator=new OwnershipCoordinator(Path.Combine(directory,"registry"));
            State.Observe(true,"{\"id\":1,\"method\":\"initialize\"}");State.Observe(false,"{\"id\":1,\"result\":{}}");
            var source=new NativeFenceRecord {Schema=1,ProfileId="alpha",Generation=Guid.NewGuid().ToString("N"),RuntimeStamp="controlled-runtime",RootPid=123,RootBirth=456,AdmissionClosedAtCreation=true};
            Binder=new HarnessTurnBinder("alpha",State,r=>{Requests.Add(r);return Coordinator.ReserveHarnessTurn("alpha",r.WorkingDirectory,r.ThreadId,r.RequestId,source,()=>true,r.ExpectedRoot);},
                (r,t)=>Coordinator.BindHarnessTurn(r,t,()=>true),(r,t)=>Coordinator.CompleteHarnessTurn(r,t,()=>true));
            observer=new HarnessLineObserver(State,false,Binder.ObserveNative);Gate=Binder.CreateGate();
            Effective(Cwd);
            if(Pump(Start(2)).Length!=0) throw new Exception("The original controlled model was refused.");
            Native(new {id=2,result=new {turn=new {id="turn"}}});
            Native(new {method="turn/started",@params=new {threadId="thread",turn=new {id="turn"}}});
            Until(()=>Binder.Read().Pending.Single().Stage=="ModelActive","The original controlled model did not bind.");
        }
        public void Native(object message) {var wire=Wire(message);observer.Feed(wire,wire.Length);}
        public void Effective(string cwd) {Native(new {method="thread/settings/updated",@params=new {threadId="thread",threadSettings=new {cwd=cwd}}});}
        public void End() {Native(new {method="turn/completed",@params=new {threadId="thread",turn=new {id="turn"}}});}
        public byte[] Pump(object message)
        {
            using(var input=new MemoryStream(Wire(message))) using(var errors=new MemoryStream())
            {Gate.Pump(input,bytes=>Sent.WriteAsync(bytes.Array,bytes.Offset,bytes.Count),bytes=>errors.WriteAsync(bytes,0,bytes.Length)).GetAwaiter().GetResult();return errors.ToArray();}
        }
        public void Dispose() {observer.End();Binder.Dispose();Sent.Dispose();}
    }
    public static int Run(string root)
    {
        checks=0;
        foreach(var steer in new[]{true,false}) foreach(var completionFirst in new[]{true,false})
        using(var fixture=new Fixture(Path.Combine(root,"active-turn-"+steer+"-"+completionFirst)))
        {
            var message=steer ? Steer(3) : Start(3);var before=fixture.Sent.Length;
            Assert(fixture.Pump(message).Length==0 && fixture.Sent.ToArray().Skip((int)before).SequenceEqual(Wire(message)),
                "Active-turn input is forwarded byte-for-byte after its own durable reservation.");
            var pending=fixture.Coordinator.Read().HarnessAdmissions.Single(a=>a.TurnId==null);var captured=fixture.Requests.Last();
            Assert(captured.ExpectedTurnId=="turn" && captured.ExpectedRoot==Native.CanonicalDirectory(fixture.Cwd) && captured.WorkingDirectory==fixture.Cwd,
                "The request pins the admitted running turn and its original physical checkout.");
            fixture.Coordinator.BeforeTool("alpha",fixture.Cwd,"thread","turn","background-tool");
            fixture.Coordinator.ChildActivity("alpha","thread","turn","child",true);
            if(completionFirst)
            {
                fixture.End();Until(()=>fixture.Binder.Read().Pending.Length==1,"The original model did not complete before the input reply.");
                Assert(fixture.Coordinator.Read().Leases.Single().Turns.Single()==pending.BarrierKey,
                    "Model completion before an input reply leaves the new admission barrier in place without an idle gap.");
            }
            if(steer) fixture.Native(new {id=3,result=new {turnId="turn"}});else fixture.Native(new {id=3,result=new {turn=new {id="turn"}}});
            Until(()=>fixture.Coordinator.Read().HarnessAdmissions.All(a=>a.TurnId=="turn"),"The active-turn reply did not bind.");
            if(!completionFirst)
            {
                Assert(fixture.Coordinator.Read().Leases.Single().Turns.SequenceEqual(new[]{"thread|turn"}),
                    "A reply for an already-running turn binds without waiting for a duplicate native turn-start event.");
                fixture.End();
            }
            Until(()=>fixture.Binder.Read().Pending.Length==0,"The controlled active-turn lifecycle did not finish.");
            var lease=fixture.Coordinator.Read().Leases.Single();
            Assert(lease.Turns.Count==0 && lease.Tools.Count==1 && lease.Children.Count==1 && lease.Owner=="alpha" && !fixture.State.Read().ObservationLost,
                "The shared model completes once while command, child and checkout ownership barriers remain independent.");
            Assert(!new JavaScriptSerializer().Serialize(fixture.Coordinator.Read()).Contains("PRIVATE"),
                "Active-turn admission stores identities and scope without the user's additional input.");
        }
        using(var fixture=new Fixture(Path.Combine(root,"active-turn-future-scope")))
        {
            var future=Path.Combine(root,"active-turn-foreign-future");Directory.CreateDirectory(future);
            fixture.Coordinator.BeginTurn("beta",future,"beta-thread","beta-turn");fixture.Coordinator.EndTurn("beta","beta-thread","beta-turn",false);
            fixture.Effective(future);var before=fixture.Sent.Length;
            Assert(fixture.Pump(Steer(3)).Length==0 && fixture.Requests.Last().WorkingDirectory==fixture.Cwd && fixture.Requests.Last().ExpectedRoot==Native.CanonicalDirectory(fixture.Cwd),
                "Explicit steering uses the running model's original folder even when future turns use another account's checkout.");
            var after=fixture.Sent.Length;var reserved=fixture.Coordinator.Read().HarnessAdmissions.Count;
            Assert(fixture.Pump(Start(4)).Length>0 && fixture.Sent.Length==after && fixture.Coordinator.Read().HarnessAdmissions.Count==reserved,
                "A turn/start that might race into the other future folder is rejected before reservation or forwarding.");
            Assert(fixture.Pump(Steer(5,"different-turn")).Length>0 && fixture.Sent.Length==after,
                "A stale or incorrect native active-turn precondition cannot reserve or forward input.");
            fixture.Coordinator.RequestHandoff(fixture.Cwd,"alpha","beta");
            Assert(fixture.Pump(Steer(6)).Length>0 && fixture.Sent.Length==after && fixture.Coordinator.Read().HarnessAdmissions.Count==reserved,
                "A pending handoff blocks new steering input in the old active folder without consulting the unrelated future folder.");
            fixture.Native(new {id=3,result=new {turnId="turn"}});fixture.End();
            Until(()=>fixture.Binder.Read().Pending.Length==0,"The admitted steer did not settle normally.");
        }
        using(var fixture=new Fixture(Path.Combine(root,"active-turn-wrong-reply")))
        {
            fixture.Pump(Steer(3));fixture.Native(new {id=3,result=new {turnId="another-turn"}});
            Assert(fixture.State.Read().LossReasons.Contains("AdmissionBinding") && fixture.Coordinator.Read().HarnessAdmissions.Single(a=>a.TurnId==null).Pending,
                "A steer reply naming another model loses coverage while preserving its exact provisional barrier.");
        }
        using(var fixture=new Fixture(Path.Combine(root,"active-turn-native-error")))
        {
            fixture.Pump(Steer(3));fixture.Native(new {id=3,error=new {message="PRIVATE_NATIVE_ERROR"}});fixture.End();
            Until(()=>fixture.Binder.Read().Pending.Length==1,"The original model did not finish after the steering error.");
            Assert(fixture.Binder.Read().Pending.Single().Stage=="UnverifiedReply" && fixture.Coordinator.Read().Leases.Single().Turns.Single().StartsWith("harness-admission:",StringComparison.Ordinal),
                "A native steering error remains an unknown admission outcome after the original model ends.");
        }
        return checks;
    }
}
