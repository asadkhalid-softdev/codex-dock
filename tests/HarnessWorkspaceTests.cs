using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessWorkspaceTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static byte[] Wire(object message)
    {return Encoding.UTF8.GetBytes(new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Serialize(message)+"\r\n");}
    private static void Observe(HarnessActivity state,bool frontend,object message)
    {
        var observer=new HarnessLineObserver(state,frontend);var wire=Wire(message);
        try {observer.Feed(wire,wire.Length);}finally {observer.End();}
    }
    private static HarnessActivity Initialized()
    {var state=new HarnessActivity();Observe(state,true,new {id=1,method="initialize"});Observe(state,false,new {id=1,result=new {}});return state;}
    private static object Start(int id,string cwd=null)
    {return new {id=id,method="turn/start",@params=new {threadId="thread",cwd=cwd,input=new[]{new {type="text",text="PRIVATE_PROMPT"}}}};}
    private static object Settings(int id,string cwd)
    {return new {id=id,method="thread/settings/update",@params=new {threadId="thread",cwd=cwd}};}
    private static void Effective(HarnessActivity state,string cwd)
    {Observe(state,false,new {method="thread/settings/updated",@params=new {threadId="thread",threadSettings=new {cwd=cwd,privateSetting="PRIVATE_SETTING"}}});}
    private static HarnessTurnAdmission Receipt(HarnessWorkRequest request)
    {return new HarnessTurnAdmission {Account="alpha",Root=@"C:\controlled\",ThreadId=request.ThreadId,RequestId=request.RequestId,
        ScopeGeneration=Guid.NewGuid().ToString("N"),RuntimeStamp="controlled-runtime",ProfilePid=123,ProfileBirth=456};}
    private sealed class Result
    {public byte[] Native,Errors;}
    private static Result Pump(HarnessFrontendGate gate,object message)
    {
        using(var input=new MemoryStream(Wire(message))) using(var native=new MemoryStream()) using(var errors=new MemoryStream())
        {
            gate.Pump(input,bytes=>native.WriteAsync(bytes.Array,bytes.Offset,bytes.Count),bytes=>errors.WriteAsync(bytes,0,bytes.Length)).GetAwaiter().GetResult();
            return new Result {Native=native.ToArray(),Errors=errors.ToArray()};
        }
    }
    public static int Run(string root)
    {
        checks=0;
        var state=Initialized();
        Observe(state,true,new {id=2,method="thread/resume",@params=new {threadId="thread"}});
        Observe(state,false,new {id=2,result=new {cwd=@"C:\effective",thread=new {id="thread",cwd=@"C:\initial",status=new {type="idle"}}}});
        Assert(state.Read().Threads.Single().WorkspaceKnown && state.Read().Threads.Single().WorkingDirectory==@"C:\effective",
            "A resume's effective top-level directory takes precedence over the thread's initial directory.");
        Observe(state,true,new {id=3,method="thread/read",@params=new {threadId="thread"}});
        Observe(state,false,new {id=3,result=new {thread=new {id="thread",cwd=@"C:\initial",status=new {type="idle"}}}});
        Assert(state.Read().Threads.Single().WorkingDirectory==@"C:\effective",
            "A later saved-history read cannot overwrite confirmed current settings.");
        string reserved=null;var calls=0;
        var gate=new HarnessFrontendGate("alpha",state,r=>{calls++;reserved=r.WorkingDirectory;return Receipt(r);},thread=>@"C:\stale-fallback");
        var change=Settings(4,@"C:\requested");var changed=Pump(gate,change);
        Assert(changed.Native.SequenceEqual(Wire(change)) && changed.Errors.Length==0 && calls==0,
            "An ordinary settings change preserves exact native bytes without starting a model or reserving work.");
        Assert(state.Read().Threads.Single().WorkspacePending && !state.Read().Threads.Single().WorkspaceKnown,
            "The old directory cannot claim current status while its replacement is pending.");
        var blocked=Pump(gate,Start(5));
        Assert(blocked.Native.Length==0 && blocked.Errors.Length>0 && calls==0,
            "A queued turn cannot use either a stale fallback or an unacknowledged override.");
        var overlapping=Pump(gate,Settings(6,@"C:\second-request"));
        Assert(overlapping.Native.Length==0 && overlapping.Errors.Length>0,
            "A second folder change cannot race a still-unacknowledged change for the same chat.");
        Effective(state,@"C:\native-spelling");
        Assert(state.Read().Threads.Single().WorkspacePending && Pump(gate,Start(7)).Native.Length==0,
            "An effective-settings notification does not discard the outstanding mutation RPC.");
        Observe(state,false,new {id=4,result=new {}});
        var admitted=Pump(gate,Start(8));
        Assert(admitted.Native.SequenceEqual(Wire(Start(8))) && admitted.Errors.Length==0 && reserved==@"C:\native-spelling",
            "Confirmed native settings win over both the request's spelling and the stale fallback.");
        Assert(!state.Read().ObservationLost && !new JavaScriptSerializer().Serialize(state.Read()).Contains("PRIVATE"),
            "Tracking workspace changes retains no prompt, history, private settings or approval decisions.");

        var overridden=Initialized();Effective(overridden,@"C:\before");string next=null;var overrideCalls=0;
        var overrides=new HarnessFrontendGate("alpha",overridden,r=>{overrideCalls++;next=r.WorkingDirectory;return Receipt(r);},thread=>@"C:\before");
        Assert(Pump(overrides,Start(2,@"C:\after")).Native.Length>0 && next==@"C:\after",
            "An explicit turn override reserves the requested folder before any native request bytes.");
        Assert(Pump(overrides,Start(3)).Native.Length==0 && overrideCalls==1,
            "The sticky turn override must be acknowledged before another turn can inherit it.");
        Observe(overridden,false,new {id=2,result=new {turn=new {id="turn"}}});
        Assert(Pump(overrides,Start(4)).Native.Length>0 && next==@"C:\after" && overrideCalls==2,
            "A successful override applies to subsequent turns even when no settings notification arrives.");

        var failed=Initialized();Effective(failed,@"C:\before");var failCalls=0;
        var failures=new HarnessFrontendGate("alpha",failed,r=>{failCalls++;return Receipt(r);},thread=>@"C:\before");
        Pump(failures,Settings(2,@"C:\attempt"));Observe(failed,false,new {id=2,error=new {message="PRIVATE_NATIVE_ERROR"}});
        Assert(Pump(failures,Start(3)).Native.Length==0 && failCalls==0 && !failed.Read().Threads.Single().WorkspaceKnown,
            "A failed mutation has an unknown outcome and cannot silently restore old or fallback settings.");
        Effective(failed,@"C:\confirmed-after-error");
        Assert(Pump(failures,Start(4)).Native.Length>0 && failCalls==1,
            "Fresh effective settings can restore workspace confidence after a failed mutation.");

        var racing=Initialized();Effective(racing,@"C:\before");var raceCalls=0;
        var races=new HarnessFrontendGate("alpha",racing,r=>{raceCalls++;Effective(racing,@"C:\during-admission");return Receipt(r);},thread=>null);
        var raced=Pump(races,Start(2));
        Assert(raced.Native.Length==0 && raceCalls==1 && Encoding.UTF8.GetString(raced.Errors).Contains("reservation is preserved") && !racing.Read().ObservationLost,
            "A workspace change during broker admission preserves the reservation and denies native forwarding.");
        var reading=Initialized();var readCalls=0;
        var reads=new HarnessFrontendGate("alpha",reading,r=>{readCalls++;return Receipt(r);},thread=>{Effective(reading,@"C:\fresh");return @"C:\stale";});
        Assert(Pump(reads,Start(2)).Native.Length==0 && readCalls==0,
            "A settings change during fallback I/O cannot be overwritten by the stale read result.");
        var reordered=Initialized();
        Observe(reordered,true,new {id=2,method="thread/resume",@params=new {threadId="thread"}});
        Effective(reordered,@"C:\newer-native-settings");
        Observe(reordered,false,new {id=2,result=new {cwd=@"C:\older-resume-response",thread=new {id="thread",cwd=@"C:\initial"}}});
        Assert(reordered.Read().Threads.Single().WorkingDirectory==@"C:\newer-native-settings",
            "A delayed resume response cannot replace newer effective settings observed after its request.");
        foreach(var reverse in new[]{false,true})
        {
            var concurrent=Initialized();Effective(concurrent,@"C:\before");
            Observe(concurrent,true,Settings(2,@"C:\first"));Observe(concurrent,true,Settings(3,@"C:\second"));
            Observe(concurrent,false,new {id=reverse ? 3 : 2,result=new {}});
            Effective(concurrent,@"C:\while-one-pending");
            Observe(concurrent,false,new {id=reverse ? 2 : 3,result=new {}});
            Assert(!concurrent.Read().Threads.Single().WorkspaceKnown && !concurrent.Read().Threads.Single().WorkspacePending,
                "Overlapping mutations in either response order retain uncertainty until all outcomes are settled.");
            Effective(concurrent,@"C:\after-both");
            Assert(concurrent.Read().Threads.Single().WorkspaceKnown && concurrent.Read().Threads.Single().WorkingDirectory==@"C:\after-both",
                "A fresh settings event after overlapping mutations settle restores the actual effective folder.");
        }
        var unknown=Initialized();var unknownCalls=0;
        var noFallback=new HarnessFrontendGate("alpha",unknown,r=>{unknownCalls++;return Receipt(r);},thread=>null);
        Assert(Pump(noFallback,Start(2)).Native.Length==0 && unknownCalls==0,
            "Without a qualified resolver, admission requires a current native settings observation.");
        foreach(var cwd in new[]{@"C:drive-relative",@"\root-relative",@"relative\folder"})
            Assert(Pump(noFallback,Start(3,cwd)).Native.Length==0 && unknownCalls==0,
                "Root-relative and drive-relative paths are not treated as absolute workspace overrides.");
        foreach(var alternate in new[]{"path","history","config"})
        {
            var parameters=new Dictionary<string,object>{{"threadId","thread"},{alternate,alternate=="history" ? (object)new[]{new {text=new string('x',8*1024*1024)}} : new string('s',4096)}};
            var wire=Wire(new {id=10,method="thread/resume",@params=parameters});
            using(var input=new MemoryStream(wire))
            {
                var projected=HarnessMetadataProjection.ReadRecord(input);var fields=(Dictionary<string,object>)projected["params"];
                Assert(fields[alternate] is bool && (bool)fields[alternate] && new JavaScriptSerializer().Serialize(projected).Length<256,
                    "Alternate resume sources are represented only by presence, including large injected histories.");
            }
            Assert(Pump(gate,new {id=10,method="thread/resume",@params=parameters}).Native.Length==0,
                "An alternate source cannot resume a different chat under the requested chat's admission.");
        }
        var checkout=Path.Combine(root,"current-workspace-ownership");Directory.CreateDirectory(checkout);
        var original=Path.Combine(checkout,"original");var protectedFolder=Path.Combine(checkout,"protected");
        Directory.CreateDirectory(original);Directory.CreateDirectory(protectedFolder);
        var coordinator=new OwnershipCoordinator(Path.Combine(checkout,"registry"));
        coordinator.BeginTurn("beta",protectedFolder,"beta-thread","beta-turn");coordinator.EndTurn("beta","beta-thread","beta-turn",false);
        var owned=Initialized();Observe(owned,true,new {id=2,method="thread/resume",@params=new {threadId="thread"}});
        Observe(owned,false,new {id=2,result=new {cwd=protectedFolder,thread=new {id="thread",cwd=original,status=new {type="idle"}}}});
        var source=new NativeFenceRecord {Schema=1,ProfileId="alpha",Generation=Guid.NewGuid().ToString("N"),RuntimeStamp="controlled-runtime",RootPid=123,RootBirth=456,AdmissionClosedAtCreation=true};
        var guarded=new HarnessFrontendGate("alpha",owned,r=>coordinator.ReserveHarnessTurn("alpha",r.WorkingDirectory,r.ThreadId,r.RequestId,source,()=>true),thread=>original);
        var conflict=Pump(guarded,Start(3));
        Assert(conflict.Native.Length==0 && Encoding.UTF8.GetString(conflict.Errors).Contains("Another account owns") &&
            coordinator.Read().Leases.Single().Owner=="beta" && coordinator.Read().HarnessAdmissions.Count==0,
            "The actual current folder's owner blocks a turn even when history and fallback point to an unowned old folder.");
        return checks;
    }
}
