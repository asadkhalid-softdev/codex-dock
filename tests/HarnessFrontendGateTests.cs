using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessFrontendGateTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static byte[] Wire(object value) {return Encoding.UTF8.GetBytes(new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Serialize(value)+"\r\n");}
    private static object Start(object id,string text="PRIVATE_PROMPT",object cwd=null)
    {return new {id=id,method="turn/start",@params=new {threadId="thread",cwd=cwd,input=new[]{new {type="text",text=text}}}};}
    private static HarnessActivity Initialized()
    {var activity=new HarnessActivity();activity.Observe(true,"{\"id\":1,\"method\":\"initialize\"}");activity.Observe(false,"{\"id\":1,\"result\":{}}");return activity;}
    private static HarnessTurnAdmission Receipt(HarnessWorkRequest request)
    {return new HarnessTurnAdmission {Account="alpha",Root=@"C:\workspace\",ThreadId=request.ThreadId,RequestId=request.RequestId,
        ScopeGeneration=Guid.NewGuid().ToString("N"),RuntimeStamp="controlled-runtime",ProfilePid=123,ProfileBirth=456};}
    private sealed class SplitStream : MemoryStream
    {
        public SplitStream(byte[] bytes) : base(bytes) {}
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken cancel)
        {return Task.FromResult(Read(buffer,offset,Math.Min(1,count)));}
    }
    private static void Pump(HarnessFrontendGate gate,Stream input,MemoryStream native,MemoryStream errors,Action<ArraySegment<byte>> inspect=null)
    {
        gate.Pump(input,bytes=>{if(inspect!=null) inspect(bytes);return native.WriteAsync(bytes.Array,bytes.Offset,bytes.Count);},
            bytes=>errors.WriteAsync(bytes,0,bytes.Length)).GetAwaiter().GetResult();
    }
    public static int Run()
    {
        checks=0;
        var catalogState=Initialized();var catalogCalls=0;
        var catalog=Wire(new {id="provider-status",method="mcpServerStatus/list",@params=new {threadId="thread",detail="toolsAndAuthOnly"}});
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(catalog))
        {
            Pump(new HarnessFrontendGate("alpha",catalogState,request=>{catalogCalls++;throw new IOException("No work should be admitted by a catalog query.");},thread=>@"C:\workspace"),input,native,errors);
            Assert(native.ToArray().SequenceEqual(catalog) && errors.Length==0 && catalogCalls==0,"Native provider inventory lookup passes unchanged without manufacturing model/work admission");
            Assert(catalogState.Read().PendingClientRequests.Single()=="s:provider-status","Provider inventory remains an observed pending native request until its response");
        }
        catalogState.Observe(false,"{\"id\":\"provider-status\",\"result\":{\"data\":[],\"nextCursor\":null}}");
        Assert(catalogState.Read().PendingClientRequests.Length==0 && !catalogState.Read().ObservationLost,"A matching provider inventory response resolves only its metadata request");
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(new {id=90,method="mcpServer/refresh",@params=new {}})))
        {
            Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{throw new Exception("Unexpected work reservation.");},thread=>@"C:\workspace"),input,native,errors);
            Assert(native.Length==0 && errors.Length>0,"Read-only provider inventory support does not authorize server refresh or other unqualified methods");
        }
        var wire=Wire(Start(2,"PRIVATE_PROMPT_é漢🙂",@"C:\override"));var state=Initialized();var calls=0;
        var borrowed=new ArraySegment<byte>();HarnessWorkRequest metadata=null;
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new SplitStream(wire))
        {
            var gate=new HarnessFrontendGate("alpha",state,request=>{calls++;metadata=request;
                Assert(native.Length==0,"No request prefix reaches the native core before ownership admission");return Receipt(request);},thread=>@"C:\workspace");
            Pump(gate,input,native,errors,bytes=>{borrowed=bytes;Assert(state.Read().PendingClientRequests.Contains("n:2"),"Request correlation is recorded before an immediate native reply is possible");});
            Assert(native.ToArray().SequenceEqual(wire) && errors.Length==0 && calls==1,"Split UTF-8/CRLF input is forwarded byte-for-byte only after one reservation");
            Assert(metadata.ThreadId=="thread" && metadata.WorkingDirectory==@"C:\override" && !new JavaScriptSerializer().Serialize(metadata).Contains("PRIVATE_PROMPT"),
                "Admission callbacks receive identity/workspace metadata without prompt content");
            Assert(borrowed.Array.Take(borrowed.Count).All(value=>value==0),"Borrowed input storage is cleared after the native write completes");
        }
        var approval=Encoding.UTF8.GetBytes("  { \"id\":55, \"result\":{\"decision\":\"accept\"}} \r\n");
        var waiting=Initialized();waiting.Observe(false,"{\"id\":55,\"method\":\"item/commandExecution/requestApproval\",\"params\":{\"threadId\":\"thread\",\"turnId\":\"turn\"}}");
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(Start("blocked")).Concat(approval).ToArray()))
        {
            var gate=new HarnessFrontendGate("alpha",waiting,request=>{throw new IOException("Another account owns this checkout.");},thread=>@"C:\workspace");
            Pump(gate,input,native,errors);
            var denial=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(errors.ToArray()));
            Assert((string)denial["id"]=="blocked" && Encoding.UTF8.GetString(errors.ToArray()).Contains("Another account owns") && !Encoding.UTF8.GetString(errors.ToArray()).Contains("PRIVATE_PROMPT"),
                "A denied start gets its own correlated ownership error without forwarding or exposing its input");
            Assert(native.ToArray().SequenceEqual(approval),"Coordinator failure does not consume, modify or block an existing approval response");
            Assert(waiting.Read().ServerRequests.Single()=="n:55" && !waiting.Read().PendingClientRequests.Any() && !waiting.Read().ObservationLost,
                "A local admission denial does not pretend that the native approval was resolved");
        }
        var lost=Initialized();lost.Lost();calls=0;
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(Start(2)).Concat(approval).ToArray()))
        {
            Pump(new HarnessFrontendGate("alpha",lost,request=>{calls++;return Receipt(request);},thread=>@"C:\workspace"),input,native,errors);
            Assert(calls==0 && native.ToArray().SequenceEqual(approval) && errors.Length>0,"Lost observation blocks new managed starts while existing replies still pass");
        }
        var lostDuringAdmission=Initialized();calls=0;
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(Start(2)).Concat(approval).ToArray()))
        {
            Pump(new HarnessFrontendGate("alpha",lostDuringAdmission,request=>{calls++;lostDuringAdmission.Lost();return Receipt(request);},thread=>@"C:\workspace"),input,native,errors);
            Assert(calls==1 && native.ToArray().SequenceEqual(approval) && errors.Length>0,
                "Observation loss during the ownership check retains its reservation and prevents native start without blocking a later reply");
        }
        foreach(var cwd in new object[]{@"relative\folder",new[]{"invalid-type"}})
        {
            calls=0;
            using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(Start(2,"PRIVATE",cwd))))
            {
                Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{calls++;return Receipt(request);},thread=>@"C:\workspace"),input,native,errors);
                Assert(calls==0 && native.Length==0 && errors.Length>0,"Invalid workspace overrides fail closed rather than falling back to another folder");
            }
        }
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(Start(2))))
        {
            calls=0;Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{calls++;return Receipt(request);},thread=>null),input,native,errors);
            Assert(calls==0 && native.Length==0 && errors.Length>0,"An unknown chat workspace cannot acquire admission");
        }
        foreach(var change in new Action<HarnessTurnAdmission>[] {r=>r.Account="other",r=>r.RequestId=Guid.NewGuid().ToString("N"),r=>r.ThreadId="other",r=>r.TurnId="already-started"})
        {
            using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(Start(2))))
            {
                Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{var receipt=Receipt(request);change(receipt);return receipt;},thread=>@"C:\workspace"),input,native,errors);
                Assert(native.Length==0 && errors.Length>0,"A mismatched or already-bound receipt cannot authorize another native start");
            }
        }
        var large=Wire(Start(2,new string('x',8*1024*1024)));calls=0;
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(large))
        {
            Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{calls++;return Receipt(request);},thread=>@"C:\workspace"),input,native,errors);
            Assert(calls==1 && native.ToArray().SequenceEqual(large) && errors.Length==0,"An eight-MiB input is held and forwarded intact while only its admission metadata is parsed");
        }
        var overflow=Initialized();calls=0;
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(Start(2,new string('x',512))).Concat(approval).ToArray()))
        {
            Pump(new HarnessFrontendGate("alpha",overflow,request=>{calls++;return Receipt(request);},thread=>@"C:\workspace",128),input,native,errors);
            Assert(calls==0 && native.ToArray().SequenceEqual(approval) && errors.Length>0 && overflow.Read().ObservationLost,
                "An oversized record is drained without leaking its prefix or ending the stream before the next approval reply");
        }
        var invalid=Initialized();var invalidWire=Encoding.UTF8.GetBytes("{\"id\":2,\"method\":\"turn/start\",\"ignored\":\"").Concat(new byte[]{0xff}).Concat(Encoding.UTF8.GetBytes("\"}\n")).Concat(approval).ToArray();
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(invalidWire))
        {
            Pump(new HarnessFrontendGate("alpha",invalid,Receipt,thread=>@"C:\workspace"),input,native,errors);
            Assert(native.ToArray().SequenceEqual(approval) && errors.Length>0 && invalid.Read().LossReasons.Contains("InvalidUtf8"),
                "Invalid UTF-8 in an ignored payload is rejected without blocking a later native reply");
        }
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Encoding.UTF8.GetBytes("{broken-json}\n").Concat(approval).ToArray()))
        {
            Pump(new HarnessFrontendGate("alpha",Initialized(),Receipt,thread=>@"C:\workspace"),input,native,errors);
            Assert(native.ToArray().SequenceEqual(approval) && errors.Length>0,"A malformed record does not forward a prefix or terminate the following approval exchange");
        }
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(new {id=3,method="thread/start",@params=new {cwd=@"C:\workspace"}})))
        {
            calls=0;Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{calls++;return Receipt(request);},thread=>@"C:\workspace"),input,native,errors);
            Assert(calls==0 && native.Length==0 && errors.Length>0,"New-chat identity creation remains explicitly unqualified rather than bypassing admission");
        }
        foreach(var method in new[]{"process/spawn","thread/queue/start","future/unknown"})
        {
            using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(Wire(new {id=4,method=method,@params=new {threadId="thread"}}).Concat(approval).ToArray()))
            {
                calls=0;Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{calls++;return Receipt(request);},thread=>@"C:\workspace"),input,native,errors);
                Assert(calls==0 && native.ToArray().SequenceEqual(approval) && errors.Length>0,
                    "Unqualified execution/queue/unknown methods cannot silently bypass admission or suppress the next approval reply");
            }
        }
        var control=Encoding.UTF8.GetBytes("{\"id\":10,\"method\":\"turn/interrupt\",\"params\":{\"threadId\":\"thread\"}}");
        using(var native=new MemoryStream()) using(var errors=new MemoryStream()) using(var input=new MemoryStream(control))
        {
            calls=0;Pump(new HarnessFrontendGate("alpha",Initialized(),request=>{calls++;throw new IOException("Offline");},thread=>null),input,native,errors);
            Assert(calls==0 && native.ToArray().SequenceEqual(control) && errors.Length==0,"A native control request at EOF bypasses ownership admission and retains its exact framing");
        }
        return checks;
    }
}
