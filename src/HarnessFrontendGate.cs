using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class HarnessWorkRequest
    {
        public string Method {get;set;}
        public object RpcId {get;set;}
        public string RequestId {get;set;}
        public string ThreadId {get;set;}
        public string WorkingDirectory {get;set;}
        public string ExpectedTurnId {get;set;}
        public string ExpectedRoot {get;set;}
    }

    // Not selected by the Desktop/CLI candidate. Production must first
    // qualify every work route, reply/event binding and serialized output mux.
    internal sealed class HarnessFrontendGate
    {
        private readonly string account;
        private readonly HarnessActivity activity;
        private readonly Func<HarnessWorkRequest,HarnessTurnAdmission> reserve;
        private readonly Func<string,string> workspaceFor;
        private readonly int maximum;
        private readonly Action<HarnessWorkRequest,HarnessTurnAdmission> forwarding;
        private readonly Action<Dictionary<string,object>> observedNative;
        private readonly bool createThreads;
        private readonly Func<string,string,HarnessWorkRequest> activeTurn;
        private const int MaximumRecord=64*1024*1024;
        private static readonly UTF8Encoding utf8=new UTF8Encoding(false,true);
        internal HarnessActivity Activity {get {return activity;}}
        // Pinned host work-producing routes, plus guarded session resume.
        private static readonly HashSet<string> workMethods=new HashSet<string>(new[]{"thread/start","thread/startAeon","thread/fork",
            "thread/resume","thread/inject_items","thread/queue/add","turn/addUserMessage","turn/start","turn/steer"},StringComparer.Ordinal);
        // Deliberately incomplete while the producer/route inventory is being
        // qualified. Unknown methods must not become an execution bypass.
        private static readonly HashSet<string> passthroughMethods=new HashSet<string>(new[]{"initialize","initialized","ping",
            "thread/read","thread/turns/list","thread/items/read","thread/items/list","thread/loaded/list","thread/list","thread/queue/list",
            "turn/interrupt","thread/settings/update","thread/sample/cancel","thread/search/cancel","thread/search/stream/cancel","thread/unsubscribe","thread/queue/delete",
            "thread/backgroundTerminals/list","thread/backgroundTerminals/terminate","command/exec/write","command/exec/terminate","command/exec/resize",
            "process/writeStdin","process/kill","process/resizePty","mcpServerStatus/list"},StringComparer.Ordinal);
        public HarnessFrontendGate(string account,HarnessActivity activity,Func<HarnessWorkRequest,HarnessTurnAdmission> reserve,Func<string,string> workspaceFor,int maximum=MaximumRecord,
            Action<HarnessWorkRequest,HarnessTurnAdmission> forwarding=null,Action<Dictionary<string,object>> observedNative=null,bool createThreads=false,
            Func<string,string,HarnessWorkRequest> activeTurn=null)
        {
            if(!HarnessTurnAdmission.Identity(account) || activity==null || reserve==null || workspaceFor==null || maximum<1 || maximum>MaximumRecord)
                throw new ArgumentException("A bounded gate and verified ownership callbacks are required.");
            this.account=account;this.activity=activity;this.reserve=reserve;this.workspaceFor=workspaceFor;this.maximum=maximum;
            this.forwarding=forwarding;this.observedNative=observedNative;
            this.createThreads=createThreads;
            this.activeTurn=activeTurn;
        }
        internal void ObserveNative(Dictionary<string,object> record) {if(observedNative!=null) observedNative(record);}
        private static string Text(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as string : null;}
        private static string RpcKey(object id)
        {
            if(id is string && HarnessTurnAdmission.Identity((string)id)) return "s:"+(string)id;
            if(id is int || id is long) return "n:"+Convert.ToString(id,CultureInfo.InvariantCulture);
            throw new FormatException("Invalid request identity.");
        }
        private static byte[] Denial(object id,string reason,int code=-32000)
        {
            reason=String.IsNullOrEmpty(reason) ? "Ownership could not be verified." : reason;
            reason=new string(reason.Take(1024).Select(c=>Char.IsControl(c) ? ' ' : c).ToArray());
            return Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {id=id,error=new {code=code,message="Codex Dock: "+reason}})+"\n");
        }
        private async Task Record(MemoryStream frame,bool overflow,Func<ArraySegment<byte>,Task> forward,Func<byte[],Task> reject)
        {
            if(overflow)
            {
                activity.Lost(HarnessLossReason.OversizedRecord);
                await reject(Denial(null,"The input record exceeds the supported size; it was not forwarded.",-32600)).ConfigureAwait(false);return;
            }
            Dictionary<string,object> message=null;byte[] denial=null;
            var bytes=frame.GetBuffer();var count=checked((int)frame.Length);
            try
            {
                utf8.GetCharCount(bytes,0,count);
                using(var input=new MemoryStream(bytes,0,count,false,true)) message=HarnessMetadataProjection.ReadRecord(input);
            }
            catch(DecoderFallbackException)
            {activity.Lost(HarnessLossReason.InvalidUtf8);denial=Denial(null,"Invalid UTF-8 input was not forwarded.",-32700);}
            catch(Exception)
            {activity.Lost(HarnessLossReason.InvalidRecord);denial=Denial(null,"Malformed input was not forwarded.",-32700);}
            if(denial!=null) {await reject(denial).ConfigureAwait(false);return;}
            object methodValue;var hasMethod=message.TryGetValue("method",out methodValue);var method=methodValue as string;
            if(hasMethod && !HarnessTurnAdmission.Identity(method))
            {activity.Lost(HarnessLossReason.InvalidRecord);await reject(Denial(null,"Invalid request method.",-32600)).ConfigureAwait(false);return;}
            var work=workMethods.Contains(method ?? "");HarnessWorkRequest admitted=null;HarnessTurnAdmission admission=null;HarnessWorkspaceChoice workspace=null;
            if(hasMethod && !work && !passthroughMethods.Contains(method))
            {
                object id;message.TryGetValue("id",out id);try {RpcKey(id);}catch {id=null;}
                await reject(Denial(id,"This native request route has not been qualified for managed admission. It was not forwarded.")).ConfigureAwait(false);return;
            }
            if(method=="thread/settings/update")
            {
                try {activity.Workspaces.CheckSettingsChange(message);}
                catch(Exception error)
                {object id;message.TryGetValue("id",out id);denial=Denial(id,error.Message);}
                if(denial!=null) {await reject(denial).ConfigureAwait(false);return;}
            }
            if(work)
            {
                object id=null;
                try
                {
                    if(!message.TryGetValue("id",out id)) throw new FormatException("A work request requires a correlation identity.");
                    var key=RpcKey(id);var state=activity.Read();
                    if(!state.Initialized || state.ObservationLost || state.CoreExited) throw new IOException("Native activity coverage is unavailable. The request was not forwarded.");
                    if(state.PendingClientRequests.Contains(key)) throw new IOException("This request identity is already pending. It was not forwarded again.");
                    object raw;var parameters=message.TryGetValue("params",out raw) ? raw as Dictionary<string,object> : null;
                    var thread=Text(parameters,"threadId");var creation=createThreads && method=="thread/start";
                    if(creation ? thread!=null : !HarnessTurnAdmission.Identity(thread)) throw new IOException("The request has no verified chat identity or qualified new-chat path.");
                    if(creation && parameters.ContainsKey("config") && parameters["config"]!=null)
                        throw new IOException("New-chat configuration overrides are not yet qualified for workspace admission.");
                    if(method=="thread/resume" && new[]{"path","history","config"}.Any(field=>parameters.ContainsKey(field) && parameters[field]!=null))
                        throw new IOException("Alternate resume identity/settings sources are not yet qualified for managed admission.");
                    object overrideCwd;
                    if(parameters.TryGetValue("cwd",out overrideCwd) && overrideCwd!=null && !(overrideCwd is string)) throw new FormatException("Invalid workspace override.");
                    string cwd;string expectedTurn=null,expectedRoot=null;
                    if(creation)
                    {
                        cwd=overrideCwd as string;
                        if(!HarnessWorkspaceTracker.Absolute(cwd)) throw new IOException("A new chat requires an explicit absolute workspace before admission.");
                    }
                    else if(method=="turn/steer")
                    {
                        expectedTurn=Text(parameters,"expectedTurnId");
                        if(!HarnessTurnAdmission.Identity(expectedTurn) || activeTurn==null || overrideCwd!=null)
                            throw new IOException("Steering requires the exact admitted active turn and its original workspace.");
                        var current=activeTurn(thread,expectedTurn);cwd=current.WorkingDirectory;expectedRoot=current.ExpectedRoot;
                    }
                    else
                    {
                        workspace=activity.Workspaces.Capture(thread,overrideCwd as string,workspaceFor);cwd=workspace.WorkingDirectory;
                        if(method=="turn/start" && state.Turns.Any(t=>t.StartsWith(thread+"|",StringComparison.Ordinal)))
                        {
                            if(activeTurn==null || overrideCwd!=null) throw new IOException("Active-turn start/override behavior is not qualified for this request.");
                            var current=activeTurn(thread,null);
                            // Unlike turn/steer, this route has no native active
                            // turn precondition. It may start a new turn if the
                            // old one ends, so both possible scopes must agree.
                            if(!String.Equals(cwd,current.WorkingDirectory,StringComparison.OrdinalIgnoreCase))
                                throw new IOException("The active turn and future turns use different folders. This start route is not yet qualified for both scopes.");
                            expectedTurn=current.ExpectedTurnId;expectedRoot=current.ExpectedRoot;
                        }
                    }
                    var request=Guid.NewGuid().ToString("N");
                    // Give the callback metadata only. Hold all native bytes
                    // until it returns a durable, matching pending receipt.
                    var receipt=reserve(new HarnessWorkRequest {Method=method,RpcId=id,ThreadId=thread,WorkingDirectory=cwd,RequestId=request,ExpectedTurnId=expectedTurn,ExpectedRoot=expectedRoot});
                    if(!HarnessTurnAdmission.Valid(receipt) || receipt.Creation!=creation || receipt.CreatedThreadId!=null || receipt.Account!=account || receipt.ThreadId!=thread || receipt.RequestId!=request || receipt.TurnId!=null)
                        throw new IOException("The ownership admission receipt is missing, mismatched or already bound. The request was not forwarded.");
                    admitted=new HarnessWorkRequest {Method=method,RpcId=id,ThreadId=thread,WorkingDirectory=cwd,RequestId=request,ExpectedTurnId=expectedTurn,ExpectedRoot=expectedRoot};admission=receipt.Copy();
                }
                catch(Exception error)
                {
                    // A broker timeout can leave a persisted reservation. No
                    // error here erases it, retries execution or closes core I/O.
                    try {if(id!=null) RpcKey(id);}catch {id=null;}
                    denial=Denial(id,error.Message);
                }
                if(denial!=null) {await reject(denial).ConfigureAwait(false);return;}
            }
            // Correlate before forwarding, including immediate native replies.
            // Approval responses and controls never consult the coordinator.
            if(work && workspace!=null && !activity.ObserveAdmitted(message,workspace))
            {await reject(Denial(admitted.RpcId,"The chat's workspace changed during admission. Its reservation is preserved and the request was not forwarded.")).ConfigureAwait(false);return;}
            if(!work || workspace==null) activity.Observe(true,new JavaScriptSerializer {MaxJsonLength=128*1024}.Serialize(message));
            if(work && activity.Read().ObservationLost)
            {
                object id;message.TryGetValue("id",out id);
                await reject(Denial(id,"Native request correlation became unavailable before forwarding. Its reservation is preserved.")).ConfigureAwait(false);return;
            }
            if(work && forwarding!=null)
            {
                try {forwarding(admitted,admission);}
                catch(Exception) {activity.Lost(HarnessLossReason.AdmissionBinding);}
                if(activity.Read().ObservationLost)
                {await reject(Denial(admitted.RpcId,"The native forwarding checkpoint could not be verified. Its reservation is preserved.")).ConfigureAwait(false);return;}
            }
            await forward(new ArraySegment<byte>(bytes,0,count)).ConfigureAwait(false);
        }
        // forward borrows bytes only until its task finishes. reject must use a
        // frame-serialized output writer; it cannot race raw native stdout.
        public async Task Pump(Stream input,Func<ArraySegment<byte>,Task> forward,Func<byte[],Task> reject)
        {
            if(input==null || forward==null || reject==null) throw new ArgumentException("Input and serialized forwarding/denial writers are required.");
            var buffer=new byte[16384];var frame=new MemoryStream();var overflow=false;
            try
            {
                int count;
                while((count=await input.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))!=0)
                {
                    for(var position=0;position<count;)
                    {
                        var newline=Array.IndexOf(buffer,(byte)10,position,count-position);var end=newline<0 ? count : newline+1;var take=end-position;
                        if(!overflow && frame.Length+take>maximum) {Array.Clear(frame.GetBuffer(),0,(int)frame.Length);frame.Dispose();frame=new MemoryStream();overflow=true;}
                        if(!overflow) frame.Write(buffer,position,take);
                        position=end;
                        if(newline<0) continue;
                        try {await Record(frame,overflow,forward,reject).ConfigureAwait(false);}
                        finally {Array.Clear(frame.GetBuffer(),0,(int)frame.Length);frame.Dispose();frame=new MemoryStream();overflow=false;}
                    }
                }
                if(frame.Length>0 || overflow) await Record(frame,overflow,forward,reject).ConfigureAwait(false);
            }
            finally {Array.Clear(buffer,0,buffer.Length);Array.Clear(frame.GetBuffer(),0,(int)frame.Length);frame.Dispose();}
        }
    }
}
