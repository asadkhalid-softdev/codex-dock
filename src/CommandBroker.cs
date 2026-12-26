using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.IO.Pipes;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class BrokerEndpoint
    {
        public string Channel {get;set;}
        public int Pid {get;set;}
        public long Birth {get;set;}
    }
    internal sealed class BrokerRequest
    {
        public string Action {get;set;}
        public string CommandId {get;set;}
        public string Root {get;set;}
        public string Target {get;set;}
        public string Account {get;set;}
        public Dictionary<string,object> Input {get;set;}
        public int CallerPid {get;set;}
        public long CallerBirth {get;set;}
        public string ThreadId {get;set;}
        public string RequestId {get;set;}
        public string TurnId {get;set;}
        public string ExpectedRoot {get;set;}
        public HarnessTurnAdmission Admission {get;set;}
    }
    internal sealed class BrokerStatus
    {
        public bool NativeTracking {get;set;}
        public OwnershipState State {get;set;}
        public Dictionary<string,string> ReadinessErrors {get;set;}
        public Dictionary<string,string> HandoffSourceErrors {get;set;}
        public string Diagnostic {get;set;}
        public string ReconciliationDiagnostic {get;set;}
        public Dictionary<string,NativeKernelActivity> NativeActivity {get;set;}
    }
    internal sealed class CommandHolder
    {
        public int Pid {get;set;}
        public long Birth {get;set;}
    }
    internal sealed class PendingEnrollment : IDisposable
    {
        public CommandEnrollment Enrollment;
        public CommandHolder Holder;
        public string Response;
        public void Dispose() {Enrollment.Dispose();}
    }

    // The launcher owns this loop. Injected readiness/holder checks keep tests
    // separate from Desktop; production must validate the installed runtime and
    // trusted hooks before supplying a policy that admits managed work.
    internal sealed class CommandBroker : IDisposable
    {
        private readonly ProfileStore profiles;
        private readonly OwnershipCoordinator coordinator;
        private readonly Func<Profile,CommandHolder> holderFor;
        private readonly Action<Profile> requireReady;
        private readonly Func<Profile,string,bool> verifyIdle;
        private readonly Func<Profile,TurnCompletionSource> turnSourceFor;
        private readonly INativeCommandTracking nativeTracking;
        private readonly string unavailableReason;
        private TurnReconciler currentTurns;
        private CommandTaskMonitor currentMonitor;
        private readonly string helper;
        private readonly Thread worker;
        private readonly ManualResetEventSlim ready=new ManualResetEventSlim();
        private readonly Dictionary<string,PendingEnrollment> pending=new Dictionary<string,PendingEnrollment>();
        private volatile bool stopping;
        private volatile bool accepting;
        internal bool IsRunning {get {return accepting && !stopping && worker.IsAlive;}}
        private Exception startupError;
        public string Diagnostic {get;private set;}
        // Normal operation coordinates ownership while the Codex harness owns
        // command execution and approvals. It needs no enrollment executable.
        public CommandBroker(ProfileStore profiles,Action<Profile> requireReady,Func<Profile,string,bool> verifyIdle=null,Func<Profile,TurnCompletionSource> turnSourceFor=null,INativeCommandTracking nativeTracking=null)
            : this(profiles,null,requireReady,null,verifyIdle,turnSourceFor,nativeTracking) {}

        internal static CommandBroker CreateUnavailable(ProfileStore profiles,string reason)
        {
            if(String.IsNullOrWhiteSpace(reason)) throw new ArgumentException("An explicit unavailable reason is required.");
            return new CommandBroker(profiles,null,p=>{throw new IOException(reason);},null,null,null,null,reason);
        }

        // Kept explicitly separate for the existing development fixtures and
        // recovery evidence. Hook requests cannot opt into command rewriting.
        internal static CommandBroker CreateEnrollmentFixture(ProfileStore profiles,string helper,Action<Profile> requireReady,Func<Profile,CommandHolder> holderFor,Func<Profile,string,bool> verifyIdle=null,Func<Profile,TurnCompletionSource> turnSourceFor=null)
        {
            if(String.IsNullOrEmpty(helper) || holderFor==null || !File.Exists(helper)) throw new ArgumentException("A verified enrollment helper and holder policy are required for the enrollment fixture.");
            return new CommandBroker(profiles,helper,requireReady,holderFor,verifyIdle,turnSourceFor,null);
        }
        private CommandBroker(ProfileStore profiles,string helper,Action<Profile> requireReady,Func<Profile,CommandHolder> holderFor,Func<Profile,string,bool> verifyIdle,Func<Profile,TurnCompletionSource> turnSourceFor,INativeCommandTracking nativeTracking,string unavailableReason=null)
        {
            this.profiles=profiles;this.helper=helper==null ? null : Path.GetFullPath(helper);this.requireReady=requireReady;this.holderFor=holderFor;
            this.verifyIdle=verifyIdle;
            this.turnSourceFor=turnSourceFor;
            this.nativeTracking=nativeTracking;
            this.unavailableReason=unavailableReason;Diagnostic=unavailableReason;
            if(nativeTracking!=null && (helper!=null || turnSourceFor==null || verifyIdle==null)) throw new ArgumentException("Native command tracking requires completion and handoff proofs without an execution wrapper.");
            if(requireReady==null) throw new ArgumentException("A verified checkout readiness policy is required.");
            coordinator=new OwnershipCoordinator(profiles.Root);
            worker=new Thread(Run) {IsBackground=true,Name="Codex Dock command broker"};worker.Start();
            if(!ready.Wait(5000)) {stopping=true;throw new TimeoutException("The command broker did not start in time.");}
            if(startupError!=null) {worker.Join(5000);ready.Dispose();throw new IOException("The command broker could not start.",startupError);}
        }
        private string Handle(BrokerRequest request,int peerPid)
        {
            if(request==null) throw new ArgumentException("Missing broker request.");
            if(request.Action=="status")
            {
                var errors=new Dictionary<string,string>();var handoffErrors=new Dictionary<string,string>();
                var activity=new Dictionary<string,NativeKernelActivity>();
                var inspector=nativeTracking as INativeActivityInspection;
                foreach(var item in profiles.Read())
                {
                    try {requireReady(item);errors[item.Id]=null;}catch(Exception error) {errors[item.Id]=error.Message;}
                    try {RequireHandoffSource(item);handoffErrors[item.Id]=null;}catch(Exception error) {handoffErrors[item.Id]=error.Message;}
                    if(inspector!=null)
                        try {activity[item.Id]=inspector.InspectActivity(item);}catch(Exception) {activity[item.Id]=new NativeKernelActivity {Verified=false};}
                }
                return new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Serialize(new BrokerStatus {NativeTracking=nativeTracking!=null,State=coordinator.Read(),ReadinessErrors=errors,HandoffSourceErrors=handoffErrors,Diagnostic=Diagnostic,ReconciliationDiagnostic=currentTurns==null ? null : currentTurns.Diagnostic,NativeActivity=activity});
            }
            // A degraded channel returns diagnostics only. It never routes
            // completion events, reconciles history or changes ownership.
            if(unavailableReason!=null) throw new IOException(unavailableReason);
            var profile=profiles.Read().SingleOrDefault(p=>p.Id==request.Account);
            if(profile==null) throw new IOException("This account is not registered in Codex Dock.");
            if(request.Action=="harness-reserve" || request.Action=="harness-reserve-thread" || request.Action=="harness-thread-created" || request.Action=="harness-bind" || request.Action=="harness-model-complete")
            {
                if(nativeTracking==null) throw new IOException("A qualified native harness connection is required for model admission.");
                requireReady(profile);
                var source=nativeTracking.AdmissionSource(profile,peerPid,request.Root,request.Action=="harness-reserve" || request.Action=="harness-reserve-thread");
                if(source==null || source.Record==null || source.StillCurrent==null) throw new IOException("The native harness admission source is unavailable.");
                if(request.Action=="harness-reserve") return new JavaScriptSerializer().Serialize(
                    coordinator.ReserveHarnessTurn(profile.Id,request.Root,request.ThreadId,request.RequestId,source.Record,source.StillCurrent,request.ExpectedRoot));
                if(request.Action=="harness-reserve-thread") return new JavaScriptSerializer().Serialize(
                    coordinator.ReserveHarnessThread(profile.Id,request.Root,request.RequestId,source.Record,source.StillCurrent));
                var admission=request.Admission;var record=source.Record;
                if(!HarnessTurnAdmission.Valid(admission) || admission.Account!=profile.Id || admission.ScopeGeneration!=record.Generation ||
                    admission.ProfilePid!=record.RootPid || admission.ProfileBirth!=record.RootBirth || admission.RuntimeStamp!=record.RuntimeStamp)
                    throw new IOException("The model admission receipt belongs to another account or native startup generation.");
                if(request.Action=="harness-thread-created") coordinator.BindHarnessThread(admission,request.ThreadId,request.Root,source.StillCurrent);
                else if(request.Action=="harness-bind") coordinator.BindHarnessTurn(admission,request.TurnId,source.StillCurrent);
                else coordinator.CompleteHarnessTurn(admission,request.TurnId,source.StillCurrent);
                return "{}";
            }
            if(request.Action=="handoff-cancel") {coordinator.CancelHandoff(request.Root,profile.Id);return "{}";}
            if(request.Action=="handoff-request" || request.Action=="handoff-complete")
            {
                var target=profiles.Read().SingleOrDefault(p=>p.Id==request.Target);
                if(target==null || target.Id==profile.Id) throw new IOException("Choose another registered account for the handoff.");
                RequireHandoffSource(profile);requireReady(target);
                if(request.Action=="handoff-request") {coordinator.RequestHandoff(request.Root,profile.Id,target.Id);return "{}";}
                if(verifyIdle==null) throw new IOException("Native idle verification is unavailable for this Desktop build. Ownership remains unchanged.");
                // Do not race a managed account reopening between a shutdown
                // proof and the ownership commit. Never wait here: an opening
                // account may itself need the serial broker for a hook reply.
                using(var launch=new Mutex(false,"Local\\CodexDock.DesktopLaunch"))
                {
                    bool acquired;try {acquired=launch.WaitOne(0);}catch(AbandonedMutexException) {acquired=true;}
                    if(!acquired) throw new IOException("An account window is opening. Retry handoff after it finishes.");
                    try
                    {
                        var physical=CheckoutPolicy.ResolveRoot(request.Root);
                        var leases=coordinator.Read().Leases.Where(l=>CheckoutPolicy.Overlaps(l.Root,physical)).ToList();
                        if(leases.Count==0 || leases.Any(l=>l.Owner!=profile.Id || l.PendingTarget!=target.Id)) throw new IOException("The selected account does not own this pending handoff.");
                        if(nativeTracking!=null) nativeTracking.VerifyHandoff(profile,target,physical);
                        currentMonitor.Reconcile();
                        coordinator.CompleteHandoff(physical,target.Id,()=>{RequireHandoffSource(profile);requireReady(target);return verifyIdle(profile,physical);});
                        return "{}";
                    }
                    finally {launch.ReleaseMutex();}
                }
            }
            if(request.Action=="revoke-command")
            {
                var task=coordinator.Read().CommandTasks.SingleOrDefault(t=>t.Id==request.CommandId && t.Account==profile.Id);
                if(task==null) throw new IOException("This command does not belong to the selected account.");
                coordinator.CancelUndispatched(task.Id,task.BrokerPid,task.BrokerStartedUtcTicks);
                PendingEnrollment revoked;
                if(pending.TryGetValue(task.Id,out revoked)) {pending.Remove(task.Id);revoked.Dispose();}
                SignalCancellation(task);return "{}";
            }
            if((request.Action!=null && request.Action!="hook") || request.Input==null) throw new ArgumentException("Unsupported broker request.");
            var input=request.Input;var hook=HookDispatcher.Field(input,"hook_event_name");
            if(nativeTracking!=null && hook!="PreToolUse") nativeTracking.VerifyHookSource(profile,input,peerPid);
            NativeFenceRecord native=null;
            if(nativeTracking!=null && hook=="PreToolUse")
            {
                requireReady(profile);
                native=nativeTracking.BeforeTool(profile,input,peerPid);
            }
            if(native!=null && HookDispatcher.Field(input,"tool_name")=="Bash")
            {
                coordinator.BeforeNativeCommand(profile.Id,HookDispatcher.Field(input,"cwd"),HookDispatcher.Field(input,"session_id"),
                    HookDispatcher.Field(input,"turn_id"),HookDispatcher.Field(input,"tool_use_id"),native);
            }
            else HookDispatcher.Handle(profile.Id,input,coordinator,()=>requireReady(profile),nativeTracking!=null);
            if(helper==null || hook!="PreToolUse" || HookDispatcher.Field(input,"tool_name")!="Bash") return "{}";
            object raw;
            var fields=input.TryGetValue("tool_input",out raw) ? raw as Dictionary<string,object> : null;
            object command;
            if(fields==null || !fields.TryGetValue("command",out command) || !(command is string)) throw new IOException("Unsupported local command schema. Update tracking before retrying.");
            if(pending.Count>=64) throw new IOException("Too many commands are awaiting enrollment. Finish or reconcile existing commands before retrying.");
            CommandTask ticket;
            using(var own=Process.GetCurrentProcess())
                ticket=coordinator.ReserveCommand(profile.Id,HookDispatcher.Field(input,"cwd"),HookDispatcher.Field(input,"session_id"),
                    HookDispatcher.Field(input,"turn_id"),HookDispatcher.Field(input,"tool_use_id"),(string)command,own.Id,own.StartTime.ToUniversalTime().Ticks);
            PendingEnrollment existing;
            if(pending.TryGetValue(ticket.Id,out existing)) return existing.Response;
            var holder=holderFor(profile);
            if(holder==null || holder.Birth<=0 || Native.ProcessStartedUtcTicks(holder.Pid)!=holder.Birth) throw new IOException("The account process changed. Reconcile tracking before retrying.");
            var enrollment=new CommandEnrollment(coordinator,ticket,(string)command);
            try
            {
                string envelope;
                using(var own=Process.GetCurrentProcess())
                    envelope=CommandEnvelope.PowerShell(helper,ticket.Id,"--enroll",enrollment.Folder,ticket.Id,own.Id.ToString(),
                        own.StartTime.ToUniversalTime().Ticks.ToString(),ticket.CommandDigest,"30000");
                var updated=new Dictionary<string,object>(fields);updated["command"]=envelope;
                // 'allow' is required for updatedInput by the hook contract.
                // PermissionRequest receives no allow decision from this broker;
                // native approval handling still needs live acceptance testing.
                var response=HookDispatcher.AsciiJson(new {hookSpecificOutput=new {hookEventName="PreToolUse",permissionDecision="allow",updatedInput=updated}});
                pending.Add(ticket.Id,new PendingEnrollment {Enrollment=enrollment,Holder=holder,Response=response});
                return response;
            }
            catch {enrollment.Dispose();throw;}
        }
        private void RequireHandoffSource(Profile profile)
        {if(nativeTracking==null) requireReady(profile);else nativeTracking.RequireHandoffSource(profile);}
        private void SignalCancellation(CommandTask task)
        {
            // This signal shortens a waiting helper's failure path. The ledger
            // revocation is authoritative even if metadata publication fails.
            try
            {
                var folder=EnrollmentExchange.DirectoryFor(task.WorkingDirectory,task.Id);
                if(Directory.Exists(folder) && !File.Exists(Path.Combine(folder,"cancelled.json")))
                    EnrollmentExchange.Publish(folder,task.Id,"cancelled.json",new {Ticket=task.Id});
            }
            catch(Exception error) {Diagnostic=error.Message;}
        }
        private void RevokeAbandonedPayloads()
        {
            // Owning this registry's broker mutex proves that no old broker
            // loop can still share pending payloads. Do not infer this from PID
            // age, missing heartbeats, tool completion, or an approval timeout.
            foreach(var task in coordinator.Read().CommandTasks.Where(t=>t.State=="pending" && t.Protocol==CommandTask.EnrollmentProtocol))
            {
                coordinator.CancelUndispatched(task.Id,task.BrokerPid,task.BrokerStartedUtcTicks);
                SignalCancellation(task);
            }
        }
        private void PollEnrollments()
        {
            foreach(var pair in pending.ToArray())
            {
                try {if(!pair.Value.Enrollment.TryAccept(helper,pair.Value.Holder.Pid,pair.Value.Holder.Birth)) continue;}
                catch(Exception error) {Diagnostic=error.Message;}
                pair.Value.Dispose();pending.Remove(pair.Key);
            }
        }
        private static bool Disconnected(Exception error)
        {
            error=error.GetBaseException();
            var io=error as IOException;
            return error is EndOfStreamException || (io!=null && new[]{109,232,233}.Contains(io.HResult&0xffff));
        }
        private static NamedPipeServerStream ResetConnection(NamedPipeServerStream server,string channel)
        {
            try {server.Disconnect();return server;}
            catch(IOException error) {if(!Disconnected(error)) throw;}
            catch(InvalidOperationException) {}
            server.Dispose();return LocalEnrollmentPipe.CreateServer(channel);
        }
        private static void Reply(NamedPipeServerStream server,string response)
        {
            EnrollmentFrame.Write(server,response,2000);
            // DisconnectNamedPipe discards unread buffered bytes. Wait for the
            // client to consume the entire reply before reusing this instance.
            // Older clients close immediately after reading instead of ACKing.
            try {EnrollmentFrame.Read(server,1000);}
            catch(IOException) {}catch(TimeoutException) {}catch(ObjectDisposedException) {}
        }
        private void Run()
        {
            var endpointPath=Path.Combine(profiles.Root,"command-broker.json");
            var owns=false;
            using(var mutex=new Mutex(false,"Local\\CodexDock.Broker."+SharedCommandBuffer.Hash(profiles.Root.ToUpperInvariant())))
            {
                try
                {
                    try {owns=mutex.WaitOne(0);}catch(AbandonedMutexException) {owns=true;}
                    if(!owns) throw new IOException("A command broker already owns this registry.");
                    if(unavailableReason==null) RevokeAbandonedPayloads();
                    var endpoint=new BrokerEndpoint {Channel="CodexDock.Enrollment."+Guid.NewGuid().ToString("N")};
                    using(var own=Process.GetCurrentProcess()) {endpoint.Pid=own.Id;endpoint.Birth=own.StartTime.ToUniversalTime().Ticks;}
                    using(var monitor=unavailableReason==null ? new CommandTaskMonitor(coordinator) : null)
                    using(var turns=unavailableReason==null ? new TurnReconciler(coordinator,profiles,turnSourceFor==null ? null : new Func<Profile,TurnCompletionSource>(p=>{requireReady(p);return turnSourceFor(p);})) : null)
                    {
                        currentMonitor=monitor;
                        currentTurns=turns;
                        // Bind the pipe before publishing its descriptor.
                        var server=LocalEnrollmentPipe.CreateServer(endpoint.Channel);
                        try
                        {
                            File.WriteAllText(endpointPath,new JavaScriptSerializer().Serialize(endpoint));accepting=true;ready.Set();
                            var nextReconcile=DateTime.MinValue;
                            while(!stopping)
                            {
                                var connection=server.WaitForConnectionAsync();
                                var connected=false;var lost=false;
                                while(!stopping && !connected)
                                {
                                    try {connected=connection.Wait(pending.Count>0 ? 20 : 250);}
                                    catch(AggregateException error)
                                    {
                                        if(!Disconnected(error)) throw;
                                        server=ResetConnection(server,endpoint.Channel);lost=true;break;
                                    }
                                    if(connected) break;
                                    if(unavailableReason!=null) continue;
                                    PollEnrollments();
                                    turns.Tick();
                                    if(monitor.ConsumeNotifications() || DateTime.UtcNow>=nextReconcile)
                                    {
                                        var problems=monitor.Reconcile();
                                        Diagnostic=problems.Count>0 ? problems.First().Value : null;
                                        nextReconcile=DateTime.UtcNow.AddSeconds(1);
                                    }
                                }
                                if(stopping) break;
                                if(lost) continue;
                                string hook=null;
                                try
                                {
                                    var peerPid=LocalEnrollmentPipe.PeerProcessId(server,true);
                                    var request=new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Deserialize<BrokerRequest>(EnrollmentFrame.Read(server,2000));
                                    if(request!=null && request.Input!=null) hook=HookDispatcher.Field(request.Input,"hook_event_name");
                                    if(nativeTracking!=null && request!=null && ((request.Input!=null && (request.Action==null || request.Action=="hook")) ||
                                        request.Action=="harness-reserve" || request.Action=="harness-reserve-thread" || request.Action=="harness-thread-created" || request.Action=="harness-bind" || request.Action=="harness-model-complete"))
                                    {
                                        long birth;
                                        using(var peer=ProcessGroup.OpenMemberIdentity(peerPid,out birth))
                                        {
                                            if(request.CallerPid!=peerPid || request.CallerBirth!=birth) throw new IOException("The hook client creation identity is missing or changed. Update the managed hook component.");
                                            Reply(server,Handle(request,peerPid));
                                        }
                                    }
                                    else Reply(server,Handle(request,peerPid));
                                }
                                catch(Exception error)
                                {
                                    Diagnostic=error.Message;
                                    // Completion failures leave their ledger barriers
                                    // intact; they must never force Stop to continue.
                                    var response=hook=="UserPromptSubmit" || hook=="PreToolUse" || hook=="PermissionRequest" || hook==null ?
                                        HookDispatcher.Block(hook,"Codex Dock: "+error.Message) : "{}";
                                    try {Reply(server,response);}catch(Exception) {}
                                }
                                // Keep the first-instance server handle bound.
                                // Recreating it could race a client still closing
                                // its handle after receiving the complete reply.
                                server=ResetConnection(server,endpoint.Channel);
                                if(unavailableReason==null) {PollEnrollments();turns.Tick();}
                            }
                        }
                        finally {server.Dispose();}
                    }
                }
                catch(Exception error) {startupError=error;Diagnostic=error.Message;ready.Set();}
                finally
                {
                    accepting=false;
                    currentMonitor=null;
                    currentTurns=null;
                    foreach(var enrollment in pending.Values) enrollment.Dispose();pending.Clear();
                    if(owns)
                    {
                        try {File.Delete(endpointPath);}catch(IOException error) {Diagnostic=error.Message;}catch(UnauthorizedAccessException error) {Diagnostic=error.Message;}
                        finally {mutex.ReleaseMutex();}
                    }
                }
            }
        }
        public void Dispose()
        {
            stopping=true;
            if(!worker.Join(5000)) throw new IOException("The command broker is still stopping; existing work was left running.");
            ready.Dispose();
        }
    }

    internal static class CommandBrokerClient
    {
        public static HarnessTurnAdmission ReserveHarnessTurn(string root,string account,string cwd,string thread,string requestId,string expectedRoot=null)
        {
            var response=Exchange(root,new BrokerRequest {Action="harness-reserve",Account=account,Root=cwd,ThreadId=thread,RequestId=requestId,ExpectedRoot=expectedRoot});
            var value=new JavaScriptSerializer().Deserialize<HarnessTurnAdmission>(response);
            if(!HarnessTurnAdmission.Valid(value) || value.Creation || value.Account!=account || value.RequestId!=requestId || value.ThreadId!=thread ||
                (expectedRoot!=null && !String.Equals(value.Root,expectedRoot,StringComparison.OrdinalIgnoreCase)))
            {RequireSuccess(response);throw new IOException("Invalid or mismatched harness admission receipt.");}
            return value;
        }
        public static HarnessTurnAdmission ReserveHarnessThread(string root,string account,string cwd,string requestId)
        {
            var response=Exchange(root,new BrokerRequest {Action="harness-reserve-thread",Account=account,Root=cwd,RequestId=requestId});
            var value=new JavaScriptSerializer().Deserialize<HarnessTurnAdmission>(response);
            if(!HarnessTurnAdmission.Valid(value) || !value.Creation || value.CreatedThreadId!=null || value.Account!=account || value.RequestId!=requestId)
            {RequireSuccess(response);throw new IOException("Invalid or mismatched chat creation receipt.");}
            return value;
        }
        public static void BindHarnessThread(string root,string account,HarnessTurnAdmission admission,string thread,string cwd)
        {RequireSuccess(Exchange(root,new BrokerRequest {Action="harness-thread-created",Account=account,Admission=admission,ThreadId=thread,Root=cwd}));}
        public static void BindHarnessTurn(string root,string account,HarnessTurnAdmission admission,string turn)
        {RequireSuccess(Exchange(root,new BrokerRequest {Action="harness-bind",Account=account,Admission=admission,TurnId=turn}));}
        public static void CompleteHarnessTurn(string root,string account,HarnessTurnAdmission admission,string turn)
        {RequireSuccess(Exchange(root,new BrokerRequest {Action="harness-model-complete",Account=account,Admission=admission,TurnId=turn}));}
        public static string Send(string root,string account,Dictionary<string,object> input)
        {return Exchange(root,new BrokerRequest {Action="hook",Account=account,Input=input});}
        public static void Revoke(string root,string account,string commandId)
        {RequireSuccess(Exchange(root,new BrokerRequest {Action="revoke-command",Account=account,CommandId=commandId}));}
        public static void Handoff(string root,string action,string account,string checkout,string target=null)
        {
            if(action!="handoff-request" && action!="handoff-cancel" && action!="handoff-complete") throw new ArgumentException("Unsupported handoff operation.");
            RequireSuccess(Exchange(root,new BrokerRequest {Action=action,Account=account,Root=checkout,Target=target}));
        }
        public static BrokerStatus Status(string root)
        {
            var response=Exchange(root,new BrokerRequest {Action="status"});
            var value=new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Deserialize<BrokerStatus>(response);
            if(value==null || value.State==null || value.ReadinessErrors==null) {RequireSuccess(response);throw new IOException("Invalid checkout status response.");}
            return value;
        }
        private static void RequireSuccess(string response)
        {
            if(response!="{}")
            {
                var fields=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(response);
                throw new IOException(HookDispatcher.Field(fields,"reason") ?? "The checkout operation could not be completed. Ownership remains unchanged.");
            }
        }
        private static string Exchange(string root,BrokerRequest request)
        {
            using(var own=Process.GetCurrentProcess()) {request.CallerPid=own.Id;request.CallerBirth=own.StartTime.ToUniversalTime().Ticks;}
            var endpoint=new JavaScriptSerializer().Deserialize<BrokerEndpoint>(File.ReadAllText(Path.Combine(root,"command-broker.json")));
            if(endpoint==null || !Native.ProcessAlive(endpoint.Pid,endpoint.Birth)) throw new IOException("Codex Dock's checkout connection is unavailable. Reopen Dock before starting managed work.");
            using(var pipe=LocalEnrollmentPipe.Connect(endpoint.Channel,1000))
            {
                if(LocalEnrollmentPipe.PeerProcessId(pipe,false)!=endpoint.Pid || !Native.ProcessAlive(endpoint.Pid,endpoint.Birth))
                    throw new IOException("The command broker identity changed. Retry after reopening Codex Dock.");
                EnrollmentFrame.Write(pipe,new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.Serialize(request),2000);
                var response=EnrollmentFrame.Read(pipe,request.Action!=null && request.Action.StartsWith("handoff-",StringComparison.Ordinal) ? 30000 : 5000);
                // A successfully received response remains valid if the peer
                // exits before this best-effort consumption acknowledgment.
                try {EnrollmentFrame.Write(pipe,"ack",1000);}catch(IOException) {}catch(TimeoutException) {}
                return response;
            }
        }
    }
}
