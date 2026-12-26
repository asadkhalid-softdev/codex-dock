using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessRelayTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    internal static int Backend()
    {
        using(var input=Console.OpenStandardInput())
        using(var output=Console.OpenStandardOutput()) input.CopyTo(output);
        Console.Error.Write("NATIVE_STDERR_UNCHANGED\r\n");return 23;
    }
    private static void Send(HarnessActivity state,bool frontend,object message)
    {state.Observe(frontend,new JavaScriptSerializer().Serialize(message));}
    private static void Project(HarnessLineObserver observer,object message)
    {var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(message)+"\n");observer.Feed(bytes,bytes.Length);}
    private static HarnessActivity Initialized()
    {
        var state=new HarnessActivity();
        Send(state,true,new {id=1,method="initialize",@params=new {clientInfo=new {name="fixture",version="1"}}});
        Send(state,false,new {id=1,result=new {}});return state;
    }
    private static object Item(string status) {return new {id="command",type="commandExecution",status=status,command="PRIVATE_COMMAND",aggregatedOutput="PRIVATE_OUTPUT"};}
    public static int Run()
    {
        checks=0;
        var state=Initialized();Assert(state.Read().Initialized && !state.Read().ObservationLost,"Initialization is correlated without retaining the handshake payload");
        Send(state,false,new {method="thread/started",@params=new {thread=new {id="thread",cwd="C:\\work",status=new {type="active"},preview="PRIVATE_PROMPT"}}});
        Send(state,false,new {method="turn/started",@params=new {threadId="thread",turn=new {id="turn"}}});
        Send(state,false,new {method="item/started",@params=new {threadId="thread",turnId="turn",item=Item("inProgress")}});
        Send(state,false,new {method="turn/completed",@params=new {threadId="thread",turn=new {id="turn"}}});
        Assert(state.Read().Turns.Length==0 && state.Read().Items.Single()=="thread|turn|command","A model turn ending does not clear a running command");
        Send(state,false,new {method="item/completed",@params=new {threadId="thread",turnId="turn",item=Item("inProgress")}});
        Assert(state.Read().Items.Length==1,"A yielded item remains active when its status is inProgress");
        Send(state,false,new {id=20,method="item/commandExecution/requestApproval",@params=new {threadId="thread",turnId="turn",itemId="command",command="PRIVATE_APPROVAL_COMMAND"}});
        Send(state,true,new {id=20,result=new {decision="accept"}});
        Assert(state.Read().ServerRequests.Length==1,"Frontend approval response alone cannot clear the native pending request");
        Send(state,false,new {method="serverRequest/resolved",@params=new {requestId=20,threadId="thread"}});
        Assert(state.Read().ServerRequests.Length==0 && state.Read().Items.Length==1,"Native approval resolution leaves command execution active");
        Send(state,false,new {method="item/completed",@params=new {threadId="thread",turnId="turn",item=Item("completed")}});
        Assert(state.Read().Items.Length==0 && !state.Read().ObservationLost,"Exact command completion removes its own observed item");
        var snapshot=new JavaScriptSerializer().Serialize(state.Read());
        Assert(!snapshot.Contains("PRIVATE_") && !snapshot.Contains("accept"),"Snapshots contain identities/status only, not commands, prompts, output, or decisions");
        Assert(state.Read().Threads.Single().WorkingDirectory=="C:\\work" && state.Read().Threads.Single().Status=="active","Thread workspace and native status remain independent of model/item completion");
        Send(state,false,new {method="thread/status/changed",@params=new {threadId="thread",status=new {type="idle"}}});
        Assert(state.Read().Threads.Single().Status=="idle","Thread status follows an explicit harness event");
        var read=state.Read();read.Threads[0].Status="forged";
        Assert(state.Read().Threads.Single().Status=="idle","A snapshot consumer cannot mutate the live observer state");
        state.Closed();Assert(state.Read().CoreExited && state.Read().ObservationLost,"Backend exit marks lost observation instead of proving idle");
        var missing=Initialized();Send(missing,false,new {method="item/completed",@params=new {threadId="t",turnId="z",item=Item("completed")}});
        Assert(missing.Read().ObservationLost,"A completion without its observed start cannot establish complete coverage");
        Assert(missing.Read().LossReasons.SequenceEqual(new[]{"UnmatchedItem"}),"Incomplete lifecycle coverage reports a bounded reason without retaining the native message");
        var optout=new HarnessActivity();Send(optout,true,new {id=1,method="initialize",@params=new {capabilities=new {optOutNotificationMethods=new[]{"item/started"}}}});
        Assert(optout.Read().ObservationLost,"Opted-out notifications cannot be mistaken for a full activity stream");
        Assert(optout.Read().LossReasons.SequenceEqual(new[]{"NotificationFilters"}),"Notification filtering can be diagnosed without recording the initialization payload");
        var supported=new HarnessActivity();Send(supported,true,new {id=1,method="initialize",@params=new {capabilities=new {optOutNotificationMethods=new[]{"codex/event/task_complete","rawResponseItem/completed","thread/closed","turn/diff/updated"}}}});
        Assert(!supported.Read().ObservationLost,"Known legacy/informational filters do not hide the required modern lifecycle stream");
        var unknown=new HarnessActivity();Send(unknown,true,new {id=1,method="initialize",@params=new {capabilities=new {optOutNotificationMethods=new[]{"future/unknownLifecycle"}}}});
        Assert(unknown.Read().ObservationLost,"Unknown notification exclusions remain unqualified rather than assuming harmlessness");
        var ids=Initialized();Send(ids,true,new {id=9,method="thread/read",@params=new {threadId="x"}});Send(ids,true,new {id="9",method="thread/read",@params=new {threadId="x"}});
        Assert(ids.Read().PendingClientRequests.Length==2 && !ids.Read().ObservationLost,"Numeric and string RPC IDs are separate namespaces");
        var wire=Encoding.UTF8.GetBytes("{\"id\":1,\"method\":\"initialize\"}\r\n{\"id\":2,\"method\":\"read/é漢🙂\"}\n");
        var tapped=new HarnessActivity();var observer=new HarnessLineObserver(tapped,true);
        foreach(var value in wire) observer.Feed(new[]{value},1);observer.End();
        Assert(!tapped.Read().ObservationLost && tapped.Read().PendingClientRequests.Length==2,"Split UTF-8 bytes and CRLF lines retain exact request correlation");
        var raw=new byte[]{0xff,0x0a,0x01,0x02};var malformed=new HarnessActivity();
        using(var source=new MemoryStream(raw)) using(var target=new MemoryStream())
        {HarnessRelay.Copy(source,target,new HarnessLineObserver(malformed,true)).GetAwaiter().GetResult();Assert(target.ToArray().SequenceEqual(raw) && malformed.Read().ObservationLost,"Invalid metadata bytes still pass through unchanged and only invalidate observation");}
        var huge=Encoding.UTF8.GetBytes(new string('x',4*1024*1024+1)+"\n");var bounded=new HarnessActivity();
        using(var source=new MemoryStream(huge)) using(var target=new MemoryStream())
        {HarnessRelay.Copy(source,target,new HarnessLineObserver(bounded,true)).GetAwaiter().GetResult();Assert(target.Length==huge.Length && bounded.Read().ObservationLost,"Oversized observations are bounded without truncating the native stream");}
        Assert(bounded.Read().LossReasons.Contains("InvalidRecord"),"Malformed native records remain unverified without truncating or logging their bytes");
        var large=Initialized();Send(large,true,new {id=99,method="config/read"});
        var largeWire=Encoding.UTF8.GetBytes("{\"id\":99,\"result\":{\"ignoredPayload\":\""+new string('x',8*1024*1024)+"\"}}\n");
        using(var source=new MemoryStream(largeWire)) using(var target=new MemoryStream())
        {HarnessRelay.Copy(source,target,new HarnessLineObserver(large,false)).GetAwaiter().GetResult();Assert(target.ToArray().SequenceEqual(largeWire) && !large.Read().ObservationLost && large.Read().PendingClientRequests.Length==0,
            "An eight-MiB native response is forwarded exactly and correlated through metadata-only streaming projection");}
        var metadata=Initialized();Send(metadata,true,new {id=100,method="thread/read"});
        var threadWire=Encoding.UTF8.GetBytes("{\"id\":100,\"result\":{\"thread\":{\"items\":[\""+new string('y',8*1024*1024)+"\"],\"id\":\"metadata-thread\",\"cwd\":\"C:\\\\workspace\",\"status\":{\"type\":\"idle\"}}}}\n");
        using(var source=new MemoryStream(threadWire)) HarnessRelay.Copy(source,Stream.Null,new HarnessLineObserver(metadata,false)).GetAwaiter().GetResult();
        Assert(!metadata.Read().ObservationLost && metadata.Read().Threads.Single().WorkingDirectory==@"C:\workspace" && metadata.Read().PendingClientRequests.Length==0,
            "Lifecycle fields after a large ignored history remain available without retaining that history");
        var lifecycle=new HarnessActivity();var frontend=new HarnessLineObserver(lifecycle,true);var backend=new HarnessLineObserver(lifecycle,false);
        Project(frontend,new {id=1,method="initialize"});Project(backend,new {id=1,result=new {}});
        Project(backend,new {method="turn/started",@params=new {threadId="t",turn=new {id="z"}}});
        Project(backend,new {method="item/started",@params=new {threadId="t",turnId="z",item=Item("inProgress")}});
        Project(backend,new {id="approval",method="item/commandExecution/requestApproval",@params=new {threadId="t",turnId="z",command="PRIVATE"}});
        Project(frontend,new {id="approval",result=new {decision="accept"}});
        Project(backend,new {method="turn/completed",@params=new {threadId="t",turn=new {id="z"}}});
        Assert(lifecycle.Read().Initialized && lifecycle.Read().Turns.Length==0 && lifecycle.Read().Items.Length==1 && lifecycle.Read().ServerRequests.Length==1 && !lifecycle.Read().ObservationLost,
            "The wire projection preserves independent tool and approval barriers after model completion");
        Project(backend,new {method="serverRequest/resolved",@params=new {requestId="approval"}});
        Project(backend,new {method="item/completed",@params=new {threadId="t",turnId="z",item=Item("completed")}});
        frontend.End();backend.End();
        Assert(!lifecycle.Read().ObservationLost && lifecycle.Read().Items.Length==0 && lifecycle.Read().ServerRequests.Length==0,
            "Exact native lifecycle fields survive projection and resolve their own barriers");
        var rejected=new HarnessActivity();var request=new HarnessLineObserver(rejected,true);var response=new HarnessLineObserver(rejected,false);
        Project(request,new {id=1,method="initialize"});Project(response,new {id=1,error=new {message="PRIVATE_ERROR"}});request.End();response.End();
        Assert(!rejected.Read().Initialized && !rejected.Read().ObservationLost,"An initialization error remains an error after its private body is discarded");
        var excessive=new HarnessActivity();var excessiveObserver=new HarnessLineObserver(excessive,true);
        Project(excessiveObserver,new {id=1,method=new string('x',5000)});excessiveObserver.End();
        Assert(excessive.Read().ObservationLost,"Lifecycle fields themselves stay bounded even when unrelated payloads can be large");
        var invalidPayload=new HarnessActivity();
        var invalidPayloadBytes=Encoding.UTF8.GetBytes("{\"id\":1,\"method\":\"initialize\",\"ignored\":\"").Concat(new byte[]{0xff}).Concat(Encoding.UTF8.GetBytes("\"}\n")).ToArray();
        using(var source=new MemoryStream(invalidPayloadBytes)) using(var target=new MemoryStream())
        {HarnessRelay.Copy(source,target,new HarnessLineObserver(invalidPayload,true)).GetAwaiter().GetResult();
            Assert(invalidPayload.Read().ObservationLost && target.ToArray().SequenceEqual(invalidPayloadBytes),"Invalid UTF-8 inside skipped payloads still invalidates observation without changing native bytes");}
        var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
        var native=Encoding.UTF8.GetBytes("RAW_PRIVATE_NATIVE_BYTES\r\n\0\u00ff");var processState=new HarnessActivity();
        using(var input=new MemoryStream(native)) using(var output=new MemoryStream()) using(var error=new MemoryStream())
        {
            var code=HarnessRelay.Run(new ProcessStartInfo(executable,"--relay-backend"),input,output,error,processState);
            Assert(code==23 && output.ToArray().SequenceEqual(native),"A real subprocess relay preserves stdin/stdout bytes and native exit code");
            Assert(Encoding.UTF8.GetString(error.ToArray())=="NATIVE_STDERR_UNCHANGED\r\n","Native stderr passes through without modification");
            Assert(processState.Read().CoreExited,"Owned core process exit is observed without terminating another process");
        }
        using(var core=Process.Start(new ProcessStartInfo(executable,"--monitor-child") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true}))
        {
            try
            {
                var pipeState=Initialized();
                using(var service=new HarnessSnapshotServer(pipeState,core,null))
                {
                    var endpoint=service.Endpoint;
                    var observed=HarnessSnapshotClient.Read(endpoint);
                    Assert(observed.Contains("\"Initialized\":true") && observed.Contains("\"qualificationOnly\":true"),"A current-user read-only pipe returns a generation-bound qualification snapshot");
                    endpoint.RelayBirth++;
                    Throws(()=>HarnessSnapshotClient.Read(endpoint),"A changed relay creation identity rejects the endpoint before use");
                    endpoint.RelayBirth--;
                    var generation=endpoint.Generation;endpoint.Generation=Guid.NewGuid().ToString("N");
                    Throws(()=>HarnessSnapshotClient.Read(endpoint),"A different observation generation rejects a response");endpoint.Generation=generation;
                    using(var pipe=LocalEnrollmentPipe.Connect(endpoint.Channel,1000))
                    {
                        EnrollmentFrame.Write(pipe,"{\"action\":\"terminate\"}",1000);
                        var denied=EnrollmentFrame.Read(pipe,1000);EnrollmentFrame.Write(pipe,"ack",1000);
                        Assert(denied.Contains("read_only_endpoint") && !core.HasExited,"The observation endpoint cannot approve, execute, or terminate native work");
                    }
                    for(var attempt=0;attempt<8;attempt++) using(var abandoned=LocalEnrollmentPipe.Connect(endpoint.Channel,1000)) {}
                    Assert(HarnessSnapshotClient.Read(endpoint).Contains("\"Initialized\":true"),"Disconnected snapshot clients do not break native observation");
                }
                Assert(!core.HasExited,"Closing the observation service leaves its native process running");
            }
            finally {core.StandardInput.Close();if(!core.WaitForExit(3000)) throw new Exception("Owned snapshot fixture did not finish normally.");}
        }
        return checks+DesktopRelayBootstrapTests.Run();
    }
}
