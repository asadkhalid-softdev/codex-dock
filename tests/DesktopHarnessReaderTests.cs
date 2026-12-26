using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class DesktopHarnessReaderTests
{
    private static int checks;
    private const string ThreadId="00000000-0000-4000-8000-000000000001";
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {var failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static Dictionary<string,object> Metadata()
    {
        return new Dictionary<string,object> {{"schemaVersion",1},{"thread",new Dictionary<string,object> {
            {"id",ThreadId},{"kind","codex"},{"hostId","local"},{"cwd",@"C:\work"},
            {"status",new Dictionary<string,object>{{"type","active"},{"activeFlags",new[]{"waitingOnApproval"}}}},
            {"title","PRIVATE_TITLE"},{"preview","PRIVATE_PROMPT"}}}};
    }
    private static string Response(Dictionary<string,object> metadata)
    {
        var json=new JavaScriptSerializer();
        return json.Serialize(new {id=1,jsonrpc="2.0",result=new {success=true,contentItems=new[]{new {type="inputText",text=json.Serialize(metadata)}}}});
    }
    private static void Changed(Action<Dictionary<string,object>,Dictionary<string,object>> change,string label)
    {
        var metadata=Metadata();change(metadata,(Dictionary<string,object>)metadata["thread"]);
        Throws(()=>DesktopHarnessReader.Parse(Response(metadata),ThreadId),label);
    }
    public static int Run()
    {
        checks=0;
        var observation=DesktopHarnessReader.Parse(Response(Metadata()),ThreadId);
        Assert(observation.Status=="active" && observation.ActiveFlags.Single()=="waitingOnApproval","Native approval activity is retained without supplying an approval response");
        Assert(observation.ThreadId==ThreadId && observation.WorkingDirectory==@"C:\work","Exact chat and workspace metadata are retained");
        Assert(!new JavaScriptSerializer().Serialize(observation).Contains("PRIVATE_"),"Native observations discard titles, previews, and arbitrary response payloads");
        Assert(!observation.DescendantCompletionQualified,"A native UI activity snapshot never claims descendant completion");
        foreach(var state in new[]{"idle","notLoaded","systemError","futureUnknownStatus"})
        {
            var metadata=Metadata();((Dictionary<string,object>)((Dictionary<string,object>)metadata["thread"])["status"])["type"]=state;
            var result=DesktopHarnessReader.Parse(Response(metadata),ThreadId);
            Assert(result.Status==state && !result.DescendantCompletionQualified,"Status "+state+" does not authorize checkout transfer");
        }
        Changed((m,t)=>m["schemaVersion"]=2,"A changed native schema is rejected");
        Changed((m,t)=>t["id"]=Guid.NewGuid().ToString(),"A response for another chat is rejected");
        Changed((m,t)=>t["hostId"]="durable","A different backend host cannot masquerade as this account's local harness");
        Changed((m,t)=>t["kind"]="chatgpt","Another conversation kind is rejected");
        Changed((m,t)=>t.Remove("cwd"),"Missing workspace is unknown");
        Changed((m,t)=>t["cwd"]="relative\\work","A relative workspace is rejected");
        Changed((m,t)=>t["cwd"]="C:work","A drive-relative workspace is rejected");
        Changed((m,t)=>t["cwd"]="\\work","A root-relative workspace is rejected");
        Changed((m,t)=>t["cwd"]="C:\\work\n","Control characters in a workspace are rejected");
        Changed((m,t)=>t["status"]=new {type=""},"Missing activity status cannot be idle evidence");
        Changed((m,t)=>t["status"]=new {type="active",activeFlags="wrong"},"Malformed activity flags are rejected");
        Changed((m,t)=>t["status"]=new {type="active",activeFlags=new[]{"bad\n"}},"Control characters in native activity flags are rejected");
        Changed((m,t)=>t["status"]=new {type="active",activeFlags=Enumerable.Repeat("x",65).ToArray()},"Excessive native flags are bounded");
        Throws(()=>DesktopHarnessReader.Parse("{\"id\":1,\"jsonrpc\":\"2.0\",\"error\":{\"message\":\"PRIVATE_ERROR\"}}",ThreadId),"Native protocol errors leave observation unavailable");
        Throws(()=>DesktopHarnessReader.Parse(Response(Metadata()).Replace("\"id\":1,","\"id\":2,"),ThreadId),"A response for another request is rejected");
        Throws(()=>DesktopHarnessReader.Parse("not JSON",ThreadId),"Malformed native framing cannot become a status");
        Throws(()=>DesktopHarnessReader.RequireChannel(@"\\remote\pipe\codex-app-tools-"+Guid.NewGuid()),"Remote pipe paths are rejected");
        Throws(()=>DesktopHarnessReader.RequireChannel("codex-app-tools-../other"),"Arbitrary pipe names are rejected");
        using(var own=Process.GetCurrentProcess())
        {
            var birth=own.StartTime.ToUniversalTime().Ticks;
            var channel="codex-app-tools-"+Guid.NewGuid();
            using(var server=new NamedPipeServerStream(channel,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous))
            {
                var worker=Task.Run(()=>{
                    server.WaitForConnection();var received=EnrollmentFrame.Read(server,2000);
                    EnrollmentFrame.Write(server,Response(Metadata()),2000);return received;
                });
                var reader=new DesktopHarnessReader("fixture",own.Id,birth,channel,ThreadId);
                var live=reader.ReadThread(ThreadId);var request=worker.GetAwaiter().GetResult();
                var parsed=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(request);
                var parameters=(Dictionary<string,object>)parsed["params"];var arguments=(Dictionary<string,object>)parameters["arguments"];
                Assert((string)parsed["method"]=="tools/call" && (string)parameters["tool"]=="read_thread" && !(bool)arguments["includeTurns"],"The only native request reads metadata without chat contents");
                Assert(live.ProfileId=="fixture" && live.DesktopPid==own.Id && live.DesktopBirth==birth && live.ObservedUtcTicks>0,"Observation records the verified account process creation identity");
            }
            Throws(()=>new DesktopHarnessReader("fixture",own.Id,birth+1,channel,ThreadId).ReadThread(ThreadId),"A reused or stale Desktop process identity is rejected before connecting");
            using(var server=new NamedPipeServerStream(channel,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous))
            {
                var worker=server.WaitForConnectionAsync();
                // Peer mismatch is tested against another live owned process.
                var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
                using(var child=Process.Start(new ProcessStartInfo(executable,"--monitor-child") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true}))
                {
                    try {Throws(()=>new DesktopHarnessReader("fixture",child.Id,child.StartTime.ToUniversalTime().Ticks,channel,ThreadId).ReadThread(ThreadId),"A pipe belonging to a different process is rejected before any metadata request");}
                    finally {child.StandardInput.Close();if(!child.WaitForExit(3000)) throw new Exception("Owned native-reader fixture did not exit.");}
                }
                if(!worker.Wait(2000)) throw new Exception("Native-reader fixture did not connect.");
            }
        }
        using(var frame=new MemoryStream(BitConverter.GetBytes(8*1024*1024+1)))
            Throws(()=>EnrollmentFrame.Read(frame,1000,8*1024*1024),"An oversized native frame is rejected before its body is allocated or read");
        return checks;
    }
}
