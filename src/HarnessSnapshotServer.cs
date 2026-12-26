using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class HarnessEndpoint
    {
        public int Schema {get;set;}
        public string Channel {get;set;}
        public int RelayPid {get;set;}
        public long RelayBirth {get;set;}
        public int CorePid {get;set;}
        public long CoreBirth {get;set;}
        public string Generation {get;set;}
        // The qualification tool is not an attached Desktop instance. A
        // consumer must never turn these snapshots into handoff permission.
        public bool QualificationOnly {get;set;}
    }
    internal sealed class HarnessSnapshotServer : IDisposable
    {
        private readonly HarnessActivity activity;
        private readonly Thread worker;
        private readonly NamedPipeServerStream pipe;
        private volatile bool stopping;
        private readonly HarnessEndpoint endpoint;
        public HarnessEndpoint Endpoint
        {
            get {return new HarnessEndpoint {Schema=endpoint.Schema,Channel=endpoint.Channel,RelayPid=endpoint.RelayPid,RelayBirth=endpoint.RelayBirth,
                CorePid=endpoint.CorePid,CoreBirth=endpoint.CoreBirth,Generation=endpoint.Generation,QualificationOnly=endpoint.QualificationOnly};}
        }
        public HarnessSnapshotServer(HarnessActivity activity,Process core,string descriptor)
        {
            this.activity=activity;
            using(var own=Process.GetCurrentProcess()) endpoint=new HarnessEndpoint {Schema=1,Channel="CodexDock.Harness."+Guid.NewGuid().ToString("N"),
                RelayPid=own.Id,RelayBirth=own.StartTime.ToUniversalTime().Ticks,CorePid=core.Id,CoreBirth=core.StartTime.ToUniversalTime().Ticks,
                Generation=Guid.NewGuid().ToString("N"),QualificationOnly=true};
            pipe=LocalEnrollmentPipe.CreateServer(endpoint.Channel);
            try
            {
                if(descriptor!=null)
                {
                    // Unique caller-selected diagnostic path; never replace an
                    // existing descriptor or touch the account/profile store.
                    using(var file=new FileStream(descriptor,FileMode.CreateNew,FileAccess.Write,FileShare.Read))
                    using(var writer=new StreamWriter(file)) {writer.Write(new JavaScriptSerializer().Serialize(endpoint));writer.Flush();file.Flush(true);}
                }
                worker=new Thread(Run) {IsBackground=true,Name="Codex Dock read-only harness snapshots"};worker.Start();
            }
            catch {pipe.Dispose();throw;}
        }
        private static bool Disconnected(Exception error)
        {
            error=error.GetBaseException();var io=error as IOException;
            return error is EndOfStreamException || (io!=null && new[]{109,232,233}.Contains(io.HResult&0xffff));
        }
        private void Run()
        {
            try
            {
                while(!stopping)
                {
                    var connection=pipe.WaitForConnectionAsync();
                    try {while(!stopping && !connection.Wait(100)) {}}
                    catch(AggregateException error) {if(!Disconnected(error)) throw;}
                    if(stopping) break;
                    try
                    {
                        LocalEnrollmentPipe.PeerProcessId(pipe,true);
                        var request=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(EnrollmentFrame.Read(pipe,1000));
                        object action;
                        var response=request!=null && request.TryGetValue("action",out action) && (action as string)=="snapshot" ?
                            new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Serialize(new {generation=endpoint.Generation,qualificationOnly=true,activity=activity.Read()}) :
                            "{\"error\":\"read_only_endpoint\"}";
                        EnrollmentFrame.Write(pipe,response,1000);
                        try {EnrollmentFrame.Read(pipe,1000);}catch(IOException) {}catch(TimeoutException) {}
                    }
                    catch(IOException) {}catch(TimeoutException) {}
                    catch(ArgumentException) {}
                    finally
                    {
                        if(!stopping) try {pipe.Disconnect();}catch(IOException error) {if(!Disconnected(error)) throw;}catch(InvalidOperationException) {}
                    }
                }
            }
            catch(Exception) {if(!stopping) activity.Lost();}
        }
        public void Dispose()
        {
            stopping=true;pipe.Dispose();
            worker.Join(3000);
        }
    }
    internal static class HarnessSnapshotClient
    {
        public static string Read(HarnessEndpoint endpoint)
        {
            if(endpoint==null || endpoint.Schema!=1 || !endpoint.QualificationOnly || endpoint.RelayBirth<=0 ||
                Native.ProcessStartedUtcTicks(endpoint.RelayPid)!=endpoint.RelayBirth) throw new IOException("The harness observation process changed.");
            using(var pipe=LocalEnrollmentPipe.Connect(endpoint.Channel,1000))
            {
                if(LocalEnrollmentPipe.PeerProcessId(pipe,false)!=endpoint.RelayPid || Native.ProcessStartedUtcTicks(endpoint.RelayPid)!=endpoint.RelayBirth)
                    throw new IOException("The harness observation peer changed.");
                EnrollmentFrame.Write(pipe,"{\"action\":\"snapshot\"}",1000);
                var response=EnrollmentFrame.Read(pipe,1000);
                try {EnrollmentFrame.Write(pipe,"ack",1000);}catch(IOException) {}catch(TimeoutException) {}
                var parsed=new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Deserialize<System.Collections.Generic.Dictionary<string,object>>(response);object generation,qualified;
                if(parsed==null || !parsed.TryGetValue("generation",out generation) || !Equals(generation,endpoint.Generation) ||
                    !parsed.TryGetValue("qualificationOnly",out qualified) || !Equals(qualified,true)) throw new IOException("The harness observation generation changed.");
                return response;
            }
        }
    }
}
