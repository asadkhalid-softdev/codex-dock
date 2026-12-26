using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodexDock
{
    internal sealed class HarnessBindingSnapshot
    {
        public bool QualificationOnly {get;set;}
        public bool Closed {get;set;}
        public string Diagnostic {get;set;}
        public HarnessBindingObservation[] Pending {get;set;}
    }
    internal sealed class HarnessBindingObservation
    {
        public string RequestId {get;set;}
        public string ThreadId {get;set;}
        public string TurnId {get;set;}
        public string Stage {get;set;}
    }

    // Metadata-only correlation. No native request is retried or rewritten.
    // Callbacks must authenticate the same immutable native source at commit.
    internal sealed class HarnessTurnBinder : IDisposable
    {
        private readonly object gate=new object();
        private readonly string account;
        private readonly HarnessActivity activity;
        private readonly Func<HarnessWorkRequest,HarnessTurnAdmission> reserve;
        private readonly Action<HarnessTurnAdmission,string> bind,complete;
        private readonly Action<HarnessTurnAdmission,string,string> created;
        private readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>();
        private readonly Dictionary<string,Entry> rpc=new Dictionary<string,Entry>();
        private readonly AutoResetEvent work=new AutoResetEvent(false);
        private readonly Thread worker;
        private readonly int maximum;
        private bool stopping;
        private string diagnostic;
        private sealed class Entry
        {
            public HarnessWorkRequest Request;
            public HarnessTurnAdmission Receipt;
            public string Rpc,Turn,Failure,CreatedThread,CreatedCwd;
            public bool Forwarding,ReplyFailed,Bound,Busy;
            public readonly HashSet<string> Starts=new HashSet<string>();
            public readonly HashSet<string> Ends=new HashSet<string>();
            public DateTime RetryAfter;
        }
        public HarnessTurnBinder(string account,HarnessActivity activity,Func<HarnessWorkRequest,HarnessTurnAdmission> reserve,
            Action<HarnessTurnAdmission,string> bind,Action<HarnessTurnAdmission,string> complete,int maximum=1024,Action<HarnessTurnAdmission,string,string> created=null)
        {
            if(!HarnessTurnAdmission.Identity(account) || activity==null || reserve==null || bind==null || complete==null || maximum<1 || maximum>1024)
                throw new ArgumentException("A bounded binding observer and verified metadata callbacks are required.");
            this.account=account;this.activity=activity;this.reserve=reserve;this.bind=bind;this.complete=complete;this.maximum=maximum;this.created=created;
            worker=new Thread(Run) {IsBackground=true,Name="Codex Dock native model metadata binding"};worker.Start();
        }
        internal HarnessFrontendGate CreateGate(Func<string,string> workspaceFor=null)
        {return new HarnessFrontendGate(account,activity,Reserve,workspaceFor ?? (thread=>null),forwarding:Forwarding,observedNative:ObserveNative,createThreads:created!=null,activeTurn:ActiveTurn);}
        private static HarnessWorkRequest Copy(HarnessWorkRequest request)
        {return new HarnessWorkRequest {Method=request.Method,RpcId=request.RpcId,RequestId=request.RequestId,ThreadId=request.ThreadId,WorkingDirectory=request.WorkingDirectory,
            ExpectedTurnId=request.ExpectedTurnId,ExpectedRoot=request.ExpectedRoot};}
        private Entry ActiveEntry(string thread,string turn)
        {
            var matches=entries.Values.Where(e=>e.Request.Method=="turn/start" && e.Request.ThreadId==thread && e.Turn==turn && e.Bound &&
                e.Starts.Contains(turn) && !e.Ends.Contains(turn) && e.Receipt!=null).ToArray();
            if(matches.Length==0 || matches.Any(e=>!String.Equals(e.Receipt.Root,matches[0].Receipt.Root,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(e.Request.WorkingDirectory,matches[0].Request.WorkingDirectory,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("The active model has no matching admitted workspace in this native connection.");
            return matches[0];
        }
        private HarnessWorkRequest ActiveTurn(string thread,string expected)
        {
            var snapshot=activity.Read();var prefix=thread+"|";var active=snapshot.Turns.Where(t=>t.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
            if(snapshot.ObservationLost || snapshot.CoreExited || active.Length!=1 || (expected!=null && active[0]!=prefix+expected))
                throw new IOException("The requested model turn is no longer the verified active turn.");
            var turn=active[0].Substring(prefix.Length);
            lock(gate)
            {
                var entry=ActiveEntry(thread,turn);
                return new HarnessWorkRequest {ThreadId=thread,ExpectedTurnId=turn,ExpectedRoot=entry.Receipt.Root,WorkingDirectory=entry.Request.WorkingDirectory};
            }
        }
        private static string RpcKey(object id)
        {
            if(id is string && HarnessTurnAdmission.Identity((string)id)) return "s:"+(string)id;
            if(id is int || id is long) return "n:"+Convert.ToString(id,CultureInfo.InvariantCulture);
            throw new FormatException("Invalid native request identity.");
        }
        private static string Text(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as string : null;}
        private static Dictionary<string,object> Object(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as Dictionary<string,object> : null;}
        internal HarnessTurnAdmission Reserve(HarnessWorkRequest request)
        {
            var observed=activity.Read();
            if(!observed.Initialized || observed.ObservationLost || observed.CoreExited) throw new IOException("Native activity coverage is unavailable for admission binding.");
            if(request==null || (request.Method=="thread/start" ? created==null || request.ThreadId!=null :
                (request.Method!="turn/start" && request.Method!="turn/steer") || !HarnessTurnAdmission.Identity(request.ThreadId)))
                throw new IOException("This request's native model correlation is not yet qualified.");
            var captured=Copy(request);var key=RpcKey(captured.RpcId);var entry=new Entry {Request=captured,Rpc=key};
            lock(gate)
            {
                if(stopping || entries.Count>=maximum || entries.ContainsKey(captured.RequestId) || rpc.ContainsKey(key))
                    throw new IOException("The native binding observer is unavailable or has unresolved request capacity.");
                if(captured.Method=="turn/steer" && !HarnessTurnAdmission.Identity(captured.ExpectedTurnId))
                    throw new IOException("A steer request requires its exact active turn precondition.");
                if(captured.ExpectedTurnId!=null)
                {
                    var original=ActiveEntry(captured.ThreadId,captured.ExpectedTurnId);
                    if(!observed.Turns.Contains(captured.ThreadId+"|"+captured.ExpectedTurnId) || captured.ExpectedRoot!=original.Receipt.Root ||
                        !String.Equals(captured.WorkingDirectory,original.Request.WorkingDirectory,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("The active turn's reserved workspace changed before admission.");
                    entry.Starts.Add(captured.ExpectedTurnId);
                }
                entries.Add(captured.RequestId,entry);rpc.Add(key,entry);
            }
            HarnessTurnAdmission receipt;
            try
            {
                // Never hold the observer lock across broker I/O.
                receipt=reserve(Copy(captured));
                if(!HarnessTurnAdmission.Valid(receipt) || receipt.Creation!=(captured.Method=="thread/start") || receipt.CreatedThreadId!=null || receipt.Account!=account || receipt.ThreadId!=captured.ThreadId ||
                    receipt.RequestId!=captured.RequestId || receipt.TurnId!=null || (captured.ExpectedRoot!=null && !String.Equals(receipt.Root,captured.ExpectedRoot,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("The native admission receipt changed.");
            }
            catch
            {
                lock(gate) {entries.Remove(captured.RequestId);rpc.Remove(key);}
                // A failed/uncertain reservation was never forwarded. Any
                // broker-side barrier is still authoritative and is not erased.
                throw;
            }
            lock(gate)
            {
                entry.Receipt=receipt.Copy();
                if(stopping) throw new IOException("The binding observer closed. The reservation is preserved.");
                return receipt.Copy();
            }
        }
        internal void Forwarding(HarnessWorkRequest request,HarnessTurnAdmission admission)
        {
            lock(gate)
            {
                Entry entry;
                if(stopping || !entries.TryGetValue(request.RequestId,out entry) || entry.Receipt==null || entry.Forwarding ||
                    !entry.Receipt.SameRequest(admission) || entry.Rpc!=RpcKey(request.RpcId) || entry.Request.ThreadId!=request.ThreadId ||
                    entry.Request.ExpectedTurnId!=request.ExpectedTurnId || entry.Request.ExpectedRoot!=request.ExpectedRoot || entry.Request.WorkingDirectory!=request.WorkingDirectory)
                    throw new IOException("The exact reserved request cannot enter native forwarding.");
                entry.Forwarding=true;
            }
        }
        // Called synchronously by the native projection worker: metadata only,
        // no disk/IPC waits. Responses may precede or follow start/completion.
        internal void ObserveNative(Dictionary<string,object> message)
        {
            var observedMethod=Text(message,"method");
            if(observedMethod!=null && observedMethod!="thread/started" && observedMethod!="turn/started" && observedMethod!="turn/completed") return;
            if(observedMethod==null && !message.ContainsKey("id")) return;
            if(activity.Read().ObservationLost) return;
            var lose=false;var unadmitted=false;
            try
            {
                lock(gate)
                {
                    if(stopping) return;
                    var method=Text(message,"method");object id;
                    if(method==null && message.TryGetValue("id",out id))
                    {
                        Entry entry;
                        if(rpc.TryGetValue(RpcKey(id),out entry))
                        {
                            rpc.Remove(entry.Rpc);
                            object error;
                            if(!entry.Forwarding || entry.Receipt==null) lose=true;
                            else if(message.TryGetValue("error",out error) && error!=null)
                            {entry.ReplyFailed=true;entry.Failure="A native start outcome remains unverified. Its admission barrier is preserved.";}
                            else
                            {
                                var result=Object(message,"result");
                                if(entry.Receipt.Creation)
                                {
                                    var thread=Text(Object(result,"thread"),"id");var cwd=Text(result,"cwd");
                                    if(!HarnessTurnAdmission.Identity(thread) || !HarnessWorkspaceTracker.Absolute(cwd) ||
                                        entries.Values.Any(other=>!System.Object.ReferenceEquals(other,entry) && other.CreatedThread==thread)) lose=true;
                                    else {entry.CreatedThread=thread;entry.CreatedCwd=cwd;}
                                }
                                else
                                {
                                    var turn=entry.Request.Method=="turn/steer" ? Text(result,"turnId") : Text(Object(result,"turn"),"id");
                                    if(!HarnessTurnAdmission.Identity(turn) || (entry.Request.Method=="turn/steer" && turn!=entry.Request.ExpectedTurnId)) lose=true;else entry.Turn=turn;
                                }
                            }
                            work.Set();
                        }
                    }
                    else if(method=="thread/started")
                    {
                        var thread=Text(Object(Object(message,"params"),"thread"),"id");
                        if(!HarnessTurnAdmission.Identity(thread)) lose=true;
                        else foreach(var entry in entries.Values.Where(e=>e.Receipt!=null && e.Receipt.Creation && e.Forwarding && !e.ReplyFailed && (e.CreatedThread==null || e.CreatedThread==thread)))
                        {if(entry.Starts.Count>=64 && !entry.Starts.Contains(thread)) lose=true;else entry.Starts.Add(thread);}
                        work.Set();
                    }
                    else if(method=="turn/started" || method=="turn/completed")
                    {
                        var parameters=Object(message,"params");var thread=Text(parameters,"threadId");var turn=Text(Object(parameters,"turn"),"id");
                        if(!HarnessTurnAdmission.Identity(thread) || !HarnessTurnAdmission.Identity(turn)) lose=true;
                        else if(method=="turn/started")
                        {
                            var candidates=entries.Values.Where(e=>e.Forwarding && !e.ReplyFailed && e.Request.ThreadId==thread && (e.Turn==null || e.Turn==turn) &&
                                (e.Request.Method!="turn/steer" || e.Request.ExpectedTurnId==turn)).ToArray();
                            if(candidates.Length==0) unadmitted=true;
                            foreach(var entry in candidates)
                            {if(entry.Starts.Count>=64 && !entry.Starts.Contains(turn)) lose=true;else entry.Starts.Add(turn);}
                            work.Set();
                        }
                        else
                        {
                            foreach(var entry in entries.Values.Where(e=>e.Request.ThreadId==thread && e.Starts.Contains(turn))) entry.Ends.Add(turn);
                            work.Set();
                        }
                    }
                }
            }
            catch(Exception) {lose=true;}
            if(unadmitted) activity.Lost(HarnessLossReason.UnadmittedTurn);
            if(lose) activity.Lost(HarnessLossReason.AdmissionBinding);
        }
        private static bool Ready(Entry entry)
        {return entry.Receipt!=null && entry.Forwarding && !entry.ReplyFailed && !entry.Busy &&
            (entry.Receipt.Creation ? entry.CreatedThread!=null && entry.Starts.Contains(entry.CreatedThread) :
                entry.Turn!=null && entry.Starts.Contains(entry.Turn) && (!entry.Bound || entry.Ends.Contains(entry.Turn)));}
        private void Run()
        {
            try
            {
                while(true)
                {
                    var state=activity.Read();Entry next=null;var completing=false;var wait=Timeout.Infinite;
                    lock(gate)
                    {
                        if(stopping) return;
                        if(state.ObservationLost || state.CoreExited || !state.Initialized)
                            diagnostic=entries.Count>0 || state.ObservationLost || state.CoreExited ? "Native activity coverage is unavailable. Existing admission/model barriers are preserved." : null;
                        else
                        {
                            var now=DateTime.UtcNow;
                            next=entries.Values.FirstOrDefault(e=>Ready(e) && e.RetryAfter<=now);
                            if(next!=null) {next.Busy=true;completing=next.Bound;}
                            else
                            {
                                var retry=entries.Values.Where(Ready).Select(e=>e.RetryAfter).DefaultIfEmpty(DateTime.MaxValue).Min();
                                if(retry!=DateTime.MaxValue) wait=(int)Math.Max(1,Math.Min(5000,(retry-now).TotalMilliseconds));
                            }
                        }
                    }
                    if(next==null) {work.WaitOne(wait);continue;}
                    try
                    {
                        if(next.Receipt.Creation) created(next.Receipt.Copy(),next.CreatedThread,next.CreatedCwd);
                        else if(completing) complete(next.Receipt.Copy(),next.Turn);else bind(next.Receipt.Copy(),next.Turn);
                        lock(gate)
                        {
                            next.Busy=false;next.RetryAfter=DateTime.MinValue;next.Failure=null;
                            if(completing || next.Receipt.Creation) entries.Remove(next.Request.RequestId);else next.Bound=true;
                            diagnostic=null;
                        }
                    }
                    catch(Exception)
                    {
                        lock(gate)
                        {
                            next.Busy=false;next.RetryAfter=DateTime.UtcNow.AddSeconds(5);
                            next.Failure="Native model metadata could not be committed. Existing barriers remain recorded.";
                        }
                    }
                }
            }
            catch(Exception) {lock(gate) {stopping=true;diagnostic="The native binding observer stopped. Existing barriers remain recorded.";}activity.Lost(HarnessLossReason.AdmissionBinding);}
            finally {work.Dispose();}
        }
        // Retry known metadata after reconnect. This never expires a record,
        // clears unknown state or repeats a native execution request.
        internal void Reconcile()
        {lock(gate) {if(stopping) return;foreach(var entry in entries.Values) entry.RetryAfter=DateTime.MinValue;work.Set();}}
        internal HarnessBindingSnapshot Read()
        {
            var state=activity.Read();
            lock(gate) return new HarnessBindingSnapshot {QualificationOnly=true,Closed=stopping,Diagnostic=
                state.ObservationLost || state.CoreExited ? "Native activity coverage is unavailable. Existing admission/model barriers are preserved." :
                diagnostic ?? entries.Values.Select(e=>e.Failure).FirstOrDefault(f=>f!=null),
                Pending=entries.Values.Select(e=>new HarnessBindingObservation {RequestId=e.Request.RequestId,ThreadId=e.CreatedThread ?? e.Request.ThreadId,TurnId=e.Turn,
                    Stage=e.Receipt==null ? "Reserving" : !e.Forwarding ? "Reserved" : e.ReplyFailed ? "UnverifiedReply" :
                    e.Receipt.Creation ? e.CreatedThread==null ? "AwaitingThreadReply" : !e.Starts.Contains(e.CreatedThread) ? "AwaitingThreadStart" : "AwaitingCreationCommit" : e.Turn==null ? "AwaitingReply" :
                    !e.Starts.Contains(e.Turn) ? "AwaitingStart" : !e.Bound ? "AwaitingBind" : e.Ends.Contains(e.Turn) ? "AwaitingCompletionCommit" : "ModelActive"}).ToArray()};
        }
        public void Dispose()
        {
            lock(gate) {if(stopping) return;stopping=true;work.Set();}
            activity.Lost(HarnessLossReason.AdmissionBinding);worker.Join(3000);
        }
    }
}
