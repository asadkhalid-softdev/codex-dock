using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodexDock
{
    public sealed class OwnershipState
    {
        public int Schema { get; set; }
        public long Revision { get; set; }
        public List<CheckoutLease> Leases { get; set; }
        public List<TrackedProcessGroup> ProcessGroups { get; set; }
        public List<CommandTask> CommandTasks {get;set;}
        public List<NativeCommandActivity> NativeCommands {get;set;}
        public List<HarnessTurnAdmission> HarnessAdmissions {get;set;}
        public List<ProviderStateRegistration> ProviderStates {get;set;}
        public OwnershipState() { Schema=6; Leases=new List<CheckoutLease>(); ProcessGroups=new List<TrackedProcessGroup>(); CommandTasks=new List<CommandTask>();NativeCommands=new List<NativeCommandActivity>();HarnessAdmissions=new List<HarnessTurnAdmission>();ProviderStates=new List<ProviderStateRegistration>(); }
    }

    internal sealed class OwnershipCoordinator
    {
        private readonly AtomicJsonFile<OwnershipState> ledger;
        private readonly string registryRoot;
        public OwnershipCoordinator(string root)
        {
            registryRoot=ProfileIsolation.PlannedDirectory(root).TrimEnd('\\');
            ledger = new AtomicJsonFile<OwnershipState>(Path.Combine(root,"ownership.json"),Valid);
            // Version 6 adds provisional new-chat barriers. Version 5 added
            // pre-forward model admission barriers; version 4
            // added activity metadata for harness-owned commands.
            // Preserve legacy reservations as unknown, non-revocable barriers.
            // Old executables reject 6 rather than dropping creation barriers.
            ledger.Update(s=> {if(s.Schema<6) {s.Schema=6;s.Revision++;}return true;});
        }

        private static bool Valid(OwnershipState state)
        {
            if(state.Schema<1 || state.Schema>7 || state.Leases==null || state.ProcessGroups==null || state.CommandTasks==null || state.NativeCommands==null || state.HarnessAdmissions==null || state.Revision<0) return false;
            if(!ProviderStatePolicy.ValidSet(state.ProviderStates,state.Leases,state.Schema)) return false;
            if(state.Schema<4 && state.NativeCommands.Count!=0) return false;
            if(state.Schema<5 && state.HarnessAdmissions.Count!=0) return false;
            if(state.Schema<6 && state.HarnessAdmissions.Any(a=>a!=null && a.Kind!=null)) return false;
            if(state.HarnessAdmissions.Any(a=>!HarnessTurnAdmission.Valid(a)) ||
                state.HarnessAdmissions.Select(a=>a.Account+"|"+a.RequestId).Distinct().Count()!=state.HarnessAdmissions.Count ||
                state.HarnessAdmissions.Any(a=>a.Pending && !state.Leases.Any(l=>l!=null && l.Owner==a.Account &&
                    String.Equals(l.Root,a.Root,StringComparison.OrdinalIgnoreCase) && l.Turns!=null && l.Turns.Contains(a.BarrierKey)))) return false;
            if(state.NativeCommands.Any(n=>!NativeCommandActivity.Valid(n)) || state.NativeCommands.Select(n=>n.Account+"|"+n.ToolKey).Distinct().Count()!=state.NativeCommands.Count ||
                state.NativeCommands.Any(n=>!n.Completed && !state.Leases.Any(l=>l.Owner==n.Account && String.Equals(l.Root,n.Root,StringComparison.OrdinalIgnoreCase) && l.Tools.Contains(n.ToolKey)))) return false;
            if(state.Leases.Any(l=>l==null)) return false;
            if(state.Schema==1 && state.CommandTasks.Count!=0) return false;
            if(state.CommandTasks.Any(t=>!CommandTask.Valid(t))) return false;
            if(state.Schema<3 && state.CommandTasks.Any(t=>t.Protocol!=null)) return false;
            if(state.CommandTasks.Select(t=>t.Id).Distinct().Count()!=state.CommandTasks.Count ||
                state.CommandTasks.Select(t=>t.Account+"|"+t.ToolKey).Distinct().Count()!=state.CommandTasks.Count) return false;
            if(state.CommandTasks.Any(t=>!t.Resolved && !state.Leases.Any(l=>l.Owner==t.Account && String.Equals(l.Root,t.Root,StringComparison.OrdinalIgnoreCase)))) return false;
            if(state.ProcessGroups.Any(g=>g==null || String.IsNullOrEmpty(g.Name) || String.IsNullOrEmpty(g.Account) || g.SeedPid<=0 || g.SeedStartedUtcTicks<=0 || g.AppPid<=0 || g.AppStartedUtcTicks<=0)) return false;
            foreach(var lease in state.Leases)
            {
                if(lease==null || String.IsNullOrEmpty(lease.Root) || !Path.IsPathRooted(lease.Root) || !lease.Root.EndsWith("\\") || String.IsNullOrEmpty(lease.Owner) || lease.Turns==null || lease.Tools==null || lease.Children==null) return false;
                if(lease.PendingTarget==lease.Owner) return false;
                if(lease.Turns.Distinct().Count()!=lease.Turns.Count || lease.Tools.Distinct().Count()!=lease.Tools.Count || lease.Children.Distinct().Count()!=lease.Children.Count) return false;
                if(state.Leases.Any(other=>!Object.ReferenceEquals(other,lease) && CheckoutPolicy.Overlaps(other.Root,lease.Root) && other.Owner!=lease.Owner)) return false;
            }
            return state.Leases.Select(l=>l.Root.ToUpperInvariant()).Distinct().Count()==state.Leases.Count;
        }

        public OwnershipState Read() { return ledger.Update(s=>s); }

        internal ProviderStateRegistration ReserveProviderState(string account,out bool created)
        {
            var allocated=false;
            var result=ledger.Update(state=>{
                var existing=state.ProviderStates.SingleOrDefault(p=>String.Equals(p.Account,account,StringComparison.OrdinalIgnoreCase));
                if(existing!=null) return existing.Copy();
                if(state.ProviderStates.Count>=ProfileLimits.Maximum) throw new IOException("Provider state already occupies the two account slots.");
                var value=ProviderStatePolicy.New(registryRoot,account);
                if(state.Leases.Any(l=>CheckoutPolicy.Overlaps(l.Root,value.Root))) throw new IOException("A checkout already owns the proposed provider state namespace. Choose a registry outside project folders.");
                state.ProviderStates.Add(value);state.Schema=7;state.Revision++;allocated=true;return value.Copy();
            });
            created=allocated;return result;
        }
        internal ProviderStateRegistration CompleteProviderState(ProviderStateRegistration expected,string directoryIdentity)
        {
            if(!ProviderStatePolicy.Valid(expected) || expected.Phase!="preparing") throw new ArgumentException("An exact pending provider registration is required.");
            return ledger.Update(state=>{
                var saved=state.ProviderStates.SingleOrDefault(p=>p.Account==expected.Account);
                if(saved==null || !saved.Same(expected)) throw new IOException("Provider state registration changed. Its reservation remains intact.");
                saved.Phase="ready";saved.DirectoryIdentity=directoryIdentity;state.Revision++;return saved.Copy();
            });
        }

        public void PrepareTracking(Profile profile)
        {
            ledger.Update(s=>
            {
                var existing=s.ProcessGroups.Where(g=>g.Account==profile.Id).ToList();
                if(existing.Count>0)
                {
                    TaskProcessTracker.VerifyCoverage(profile,existing);
                    return true;
                }
                s.ProcessGroups.AddRange(TaskProcessTracker.AttachIdle(profile)); s.Revision++; return true;
            });
        }

        public void RequireTracking(Profile profile)
        {
            ledger.Update(s=> { TaskProcessTracker.VerifyCoverage(profile,s.ProcessGroups.Where(g=>g.Account==profile.Id).ToList()); return true; });
        }

        public void BeginTurn(string account,string cwd,string session,string turn)
        {
            var root = CheckoutPolicy.ResolveRoot(cwd);
            var key = TurnKey(session,turn);
            ledger.Update(s=> { ProviderStatePolicy.RequireProject(s,root);CheckoutPolicy.Start(s.Leases,root,account,key); s.Revision++; return true; });
        }

        internal HarnessTurnAdmission ReserveHarnessTurn(string account,string cwd,string thread,string requestId,NativeFenceRecord source,Func<bool> sourceStillCurrent,string expectedRoot=null)
        {return ReserveHarnessAdmission(account,cwd,thread,requestId,null,source,sourceStillCurrent,expectedRoot);}

        internal HarnessTurnAdmission ReserveHarnessThread(string account,string cwd,string requestId,NativeFenceRecord source,Func<bool> sourceStillCurrent)
        {return ReserveHarnessAdmission(account,cwd,null,requestId,"thread/start",source,sourceStillCurrent);}

        private HarnessTurnAdmission ReserveHarnessAdmission(string account,string cwd,string thread,string requestId,string kind,NativeFenceRecord source,Func<bool> sourceStillCurrent,string expectedRoot=null)
        {
            if(source==null || source.Schema!=1 || source.ProfileId!=account || !source.AdmissionClosedAtCreation || source.ObservationLost || sourceStillCurrent==null)
                throw new IOException("A verified native source is required before reserving model admission.");
            var value=new HarnessTurnAdmission {Account=account,Root=CheckoutPolicy.ResolveRoot(cwd),ThreadId=thread,RequestId=requestId,Kind=kind,
                ScopeGeneration=source.Generation,RuntimeStamp=source.RuntimeStamp,ProfilePid=source.RootPid,ProfileBirth=source.RootBirth};
            if(!HarnessTurnAdmission.Valid(value)) throw new ArgumentException("Incomplete harness admission identity.");
            if(expectedRoot!=null && !String.Equals(value.Root,expectedRoot,StringComparison.OrdinalIgnoreCase))
                throw new IOException("The active model's physical checkout changed. No new request was admitted.");
            return ledger.Update(state=>
            {
                if(!sourceStillCurrent()) throw new IOException("The native admission source changed. No request may be forwarded.");
                var existing=state.HarnessAdmissions.SingleOrDefault(a=>a.Account==account && a.RequestId==requestId);
                if(existing!=null)
                {
                    if(!existing.SameRequest(value)) throw new IOException("The harness request identity changed. Ownership remains unchanged.");
                    return existing.Copy(); // A receipt, never permission to replay execution.
                }
                if(state.HarnessAdmissions.Count>=8192) throw new IOException("Harness admission history needs reconciliation before more work can start.");
                if(kind==null && state.HarnessAdmissions.Any(a=>!a.Creation && a.Account==account && a.ThreadId==thread && a.TurnId==null))
                    throw new IOException("A previous model-start request for this chat is still unverified.");
                ProviderStatePolicy.RequireProject(state,value.Root);
                CheckoutPolicy.Start(state.Leases,value.Root,account,value.BarrierKey);
                state.HarnessAdmissions.Add(value);state.Revision++;return value.Copy();
            });
        }

        internal void BindHarnessThread(HarnessTurnAdmission admission,string thread,string cwd,Func<bool> sourceStillCurrent)
        {
            if(!HarnessTurnAdmission.Valid(admission) || !admission.Creation || !HarnessTurnAdmission.Identity(thread) || sourceStillCurrent==null)
                throw new ArgumentException("Exact provisional admission and created chat identities are required.");
            var captured=admission.Copy();var root=CheckoutPolicy.ResolveRoot(cwd);
            if(!String.Equals(root,captured.Root,StringComparison.OrdinalIgnoreCase)) throw new IOException("The created chat's effective checkout differs from its reserved checkout. Its barrier remains recorded.");
            ledger.Update(state=>{
                if(!sourceStillCurrent()) throw new IOException("The native creation source changed. Its reservation remains active.");
                var saved=state.HarnessAdmissions.SingleOrDefault(a=>a.Account==captured.Account && a.RequestId==captured.RequestId);
                if(saved==null || !saved.SameRequest(captured)) throw new IOException("The persisted chat creation identity changed.");
                if(saved.CreatedThreadId!=null)
                {if(saved.CreatedThreadId!=thread) throw new IOException("The request already created another chat.");return true;}
                var lease=state.Leases.Single(l=>l.Owner==saved.Account && String.Equals(l.Root,saved.Root,StringComparison.OrdinalIgnoreCase));
                if(!lease.Turns.Remove(saved.BarrierKey)) throw new IOException("The provisional chat creation barrier is missing.");
                saved.CreatedThreadId=thread;state.Revision++;return true;
            });
        }

        internal void BindHarnessTurn(HarnessTurnAdmission admission,string turn,Func<bool> sourceStillCurrent)
        {
            if(!HarnessTurnAdmission.Valid(admission) || admission.Creation || !HarnessTurnAdmission.Identity(turn) || sourceStillCurrent==null)
                throw new ArgumentException("Exact native admission and turn identities are required.");
            var captured=admission.Copy();
            ledger.Update(state=>
            {
                if(!sourceStillCurrent()) throw new IOException("The native admission source changed. Its reservation remains active.");
                var saved=state.HarnessAdmissions.SingleOrDefault(a=>a.Account==captured.Account && a.RequestId==captured.RequestId);
                if(saved==null || !saved.SameRequest(captured)) throw new IOException("The persisted model admission identity changed.");
                if(saved.TurnId!=null)
                {
                    if(saved.TurnId!=turn) throw new IOException("The request was already bound to another native turn.");
                    return true;
                }
                var lease=state.Leases.Single(l=>l.Owner==saved.Account && String.Equals(l.Root,saved.Root,StringComparison.OrdinalIgnoreCase));
                if(!lease.Turns.Contains(saved.BarrierKey)) throw new IOException("The model admission barrier is missing.");
                // This was accepted before a pending handoff. Replace its
                // barrier atomically rather than admitting a new turn now.
                var key=TurnKey(saved.ThreadId,turn);
                if(!lease.Turns.Contains(key)) lease.Turns.Add(key);
                lease.Turns.Remove(saved.BarrierKey);saved.TurnId=turn;state.Revision++;return true;
            });
        }

        internal void CompleteHarnessTurn(HarnessTurnAdmission admission,string turn,Func<bool> sourceStillCurrent)
        {
            if(!HarnessTurnAdmission.Valid(admission) || admission.Creation || !HarnessTurnAdmission.Identity(turn) || sourceStillCurrent==null)
                throw new ArgumentException("Exact native admission and terminal turn identities are required.");
            var captured=admission.Copy();
            ledger.Update(state=>
            {
                if(!sourceStillCurrent()) throw new IOException("The native terminal observation source changed. Its model marker remains active.");
                var saved=state.HarnessAdmissions.SingleOrDefault(a=>a.Account==captured.Account && a.RequestId==captured.RequestId);
                if(saved==null || !saved.SameRequest(captured) || saved.TurnId!=turn)
                    throw new IOException("The terminal model observation does not match its bound admission.");
                var key=TurnKey(saved.ThreadId,turn);var removed=0;
                foreach(var lease in state.Leases.Where(l=>l.Owner==saved.Account)) if(lease.Turns.Remove(key)) removed++;
                // Native model completion says nothing about running tools,
                // approvals, child agents or the fresh kernel process fence.
                if(removed>0) state.Revision++;return true;
            });
        }

        public void BeforeTool(string account,string cwd,string session,string turn,string tool)
        {
            var root = CheckoutPolicy.ResolveRoot(cwd);
            var turnKey = TurnKey(session,turn); var toolKey = ToolKey(session,turn,tool);
            ledger.Update(s=>
            {
                AdmitTool(s,root,account,turnKey,toolKey);s.Revision++;return true;
            });
        }
        private static void AdmitTool(OwnershipState state,string root,string account,string turn,string tool)
        {
            ProviderStatePolicy.RequireProject(state,root);
            var group=state.Leases.Where(l=>CheckoutPolicy.Overlaps(l.Root,root)).ToList();
            if(group.Any(l=>l.Owner!=account)) throw new InvalidOperationException("Another account owns this checkout. The tool was blocked.");
            var exact=group.SingleOrDefault(l=>String.Equals(l.Root,root,StringComparison.OrdinalIgnoreCase));
            if(exact==null || !exact.Turns.Contains(turn)) exact=CheckoutPolicy.Start(state.Leases,root,account,turn);
            if(exact.Uncertain) throw new InvalidOperationException("Checkout activity needs reconciliation before tools can run.");
            if(!exact.Tools.Contains(tool)) exact.Tools.Add(tool);
        }
        internal void BeforeNativeCommand(string account,string cwd,string session,string turn,string tool,NativeFenceRecord source)
        {
            Guid generation;
            if(source==null || source.ProfileId!=account || source.Schema!=1 || !source.AdmissionClosedAtCreation || !source.SealedBeforeFirstTool || source.ObservationLost ||
                !Guid.TryParseExact(source.Generation,"N",out generation) || source.RootPid<=0 || source.RootBirth<=0 || String.IsNullOrEmpty(source.RuntimeStamp))
                throw new IOException("Native command tracking lacks guarded startup provenance.");
            var root=CheckoutPolicy.ResolveRoot(cwd);var turnKey=TurnKey(session,turn);var toolKey=ToolKey(session,turn,tool);
            ledger.Update(state=>
            {
                var existing=state.NativeCommands.SingleOrDefault(n=>n.Account==account && n.ToolKey==toolKey);
                if(state.CommandTasks.Any(t=>t.Account==account && t.ToolKey==toolKey)) throw new IOException("This command belongs to an earlier tracking protocol. Reconcile it before retrying.");
                if(existing!=null && (existing.Completed || existing.ScopeGeneration!=source.Generation || existing.ProfilePid!=source.RootPid || existing.ProfileBirth!=source.RootBirth ||
                    existing.RuntimeStamp!=source.RuntimeStamp || !String.Equals(existing.Root,root,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("The native command identity changed or already completed. Ownership remains unchanged.");
                AdmitTool(state,root,account,turnKey,toolKey);
                if(existing==null) state.NativeCommands.Add(new NativeCommandActivity {Account=account,Root=root,ToolKey=toolKey,ScopeGeneration=source.Generation,
                    RuntimeStamp=source.RuntimeStamp,ProfilePid=source.RootPid,ProfileBirth=source.RootBirth});
                state.Revision++;return true;
            });
        }

        public CommandTask ReserveCommand(string account,string cwd,string session,string turn,string tool,string command,int brokerPid=0,long brokerBirth=0)
        {
            if(command==null) throw new ArgumentException("The command is missing.");
            if((brokerPid!=0 || brokerBirth!=0) && (brokerPid<=0 || brokerBirth<=0 || Native.ProcessStartedUtcTicks(brokerPid)!=brokerBirth))
                throw new ArgumentException("The enrollment broker identity is unavailable or changed.");
            var directory=Native.CanonicalDirectory(cwd);
            var root=CheckoutPolicy.ResolveRoot(directory);
            var turnKey=TurnKey(session,turn);var toolKey=ToolKey(session,turn,tool);
            string digest;
            using(var hash=System.Security.Cryptography.SHA256.Create())
                digest=BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(command))).Replace("-","").ToLowerInvariant();
            return ledger.Update(s=>
            {
                ProviderStatePolicy.RequireProject(s,root);
                var existing=s.CommandTasks.SingleOrDefault(t=>t.Account==account && t.ToolKey==toolKey);
                if(existing!=null)
                {
                    if(!String.Equals(existing.WorkingDirectory,directory,StringComparison.OrdinalIgnoreCase) || existing.CommandDigest!=digest) throw new InvalidOperationException("The reserved command changed. Its checkout remains protected.");
                    if(existing.State!="pending") throw new InvalidOperationException("This command invocation was already enrolled or completed. It cannot start again.");
                    if(existing.BrokerPid!=brokerPid || existing.BrokerStartedUtcTicks!=brokerBirth) throw new InvalidOperationException("A different broker reserved this command. Reconcile it before retrying.");
                    return existing;
                }
                var overlapping=s.Leases.Where(l=>CheckoutPolicy.Overlaps(l.Root,root)).ToList();
                if(overlapping.Any(l=>l.Owner!=account)) throw new InvalidOperationException("Another account owns this checkout. The command was blocked.");
                var lease=overlapping.SingleOrDefault(l=>String.Equals(l.Root,root,StringComparison.OrdinalIgnoreCase));
                if(lease==null || !lease.Turns.Contains(turnKey)) lease=CheckoutPolicy.Start(s.Leases,root,account,turnKey);
                if(lease.Uncertain) throw new InvalidOperationException("Checkout activity needs reconciliation before commands can run.");
                if(!lease.Tools.Contains(toolKey)) lease.Tools.Add(toolKey);
                var task=new CommandTask {Id=Guid.NewGuid().ToString("N"),Account=account,Root=root,WorkingDirectory=directory,ToolKey=toolKey,CommandDigest=digest,State="pending",
                    Protocol=brokerPid==0 ? null : CommandTask.EnrollmentProtocol,BrokerPid=brokerPid,BrokerStartedUtcTicks=brokerBirth};
                s.CommandTasks.Add(task);s.Revision++;return task;
            });
        }

        // Call only from the broker's serialized loop while it owns the registry
        // mutex. This protocol commits tracking before sharing command bytes;
        // a still-pending reservation therefore has never released its source.
        // Do not clear turn/tool/approval activity: those have separate evidence.
        public void CancelUndispatched(string id,int brokerPid,long brokerBirth)
        {
            ledger.Update(s=>
            {
                var task=FindTask(s,id);
                if(task.Protocol!=CommandTask.EnrollmentProtocol || task.BrokerPid!=brokerPid || task.BrokerStartedUtcTicks!=brokerBirth)
                    throw new InvalidOperationException("This reservation has no verified withheld-payload protocol. Ownership remains unchanged.");
                if(task.State=="cancelled") return true;
                if(task.State!="pending") throw new InvalidOperationException("The command already enrolled. Wait for its processes to finish; it cannot be revoked as undispatched.");
                task.State="cancelled";s.Revision++;return true;
            });
        }

        public void RecordCommandTracking(string id,TaskJobReference reference)
        {
            if(!TaskJobReference.Valid(reference)) throw new ArgumentException("The task tracking reference is incomplete.");
            ledger.Update(s=>
            {
                var task=FindTask(s,id);
                if(task.State!="pending") throw new InvalidOperationException("The command is no longer waiting for enrollment.");
                using(var group=ProcessGroup.CopyFromProcess(reference.HolderPid,reference.HolderStartedUtcTicks,reference.Handle))
                {
                    var members=group.ProcessIds();
                    if(members.Contains(reference.HolderPid) || !members.Contains(reference.ShellPid) || Native.ProcessStartedUtcTicks(reference.ShellPid)!=reference.ShellStartedUtcTicks)
                        throw new InvalidOperationException("The task group does not contain its declared live shell, or contains the profile holder.");
                }
                task.Reference=reference;task.State="tracking";s.Revision++;return true;
            });
        }

        public void ProveCommandEmpty(string id)
        {
            ledger.Update(s=>
            {
                var task=FindTask(s,id);
                if(task.ProvedEmpty) return true;
                if(task.State!="tracking") throw new InvalidOperationException("A command without verified enrollment cannot be declared finished.");
                var reference=task.Reference;
                using(var group=ProcessGroup.CopyFromProcess(reference.HolderPid,reference.HolderStartedUtcTicks,reference.Handle))
                    if(group.ProcessIds().Count!=0) throw new InvalidOperationException("Command processes still exist. The checkout remains with its current owner.");
                // Commit the kernel-empty proof before releasing its retained
                // handle. A crash between these two operations preserves proof.
                task.State="empty";s.Revision++;return true;
            });
        }

        public void ReleaseCommandReference(string id)
        {
            var reference=ledger.Update(s=>
            {
                var task=FindTask(s,id);
                if(task.State=="released") return null;
                if(task.State=="releasing") throw new InvalidOperationException("A previous cleanup attempt was interrupted. Its handle value will not be closed again.");
                if(task.State!="empty") throw new InvalidOperationException("Only a command with a persisted empty proof can release its tracking reference.");
                // Persist a one-shot release claim before closing a remote
                // handle. A crash or failed final write must never close that
                // numeric value again: Windows may have reused it by then.
                task.State="releasing";s.Revision++;return task.Reference;
            });
            if(reference==null) return;
            using(var group=ProcessGroup.CopyFromProcess(reference.HolderPid,reference.HolderStartedUtcTicks,reference.Handle))
                group.ReleaseRetainedHandleWhenEmpty(reference.HolderPid,reference.HolderStartedUtcTicks,reference.Handle);
            ledger.Update(s=>
            {
                var task=FindTask(s,id);
                if(task.State!="releasing") throw new InvalidOperationException("The tracking cleanup state changed unexpectedly.");
                task.State="released";s.Revision++;return true;
            });
        }

        private static CommandTask FindTask(OwnershipState state,string id)
        {
            var task=state.CommandTasks.SingleOrDefault(t=>t.Id==id);
            if(task==null) throw new InvalidOperationException("The command reservation is missing. Ownership remains unchanged.");
            return task;
        }

        public void AfterTool(string account,string session,string turn,string tool)
        {
            var key = ToolKey(session,turn,tool);
            var prefix=TurnKey(session,turn)+"|";
            ledger.Update(s=>
            {
                foreach(var lease in s.Leases.Where(l=>l.Owner==account))
                {
                    lease.Tools.Remove(key);
                    if(!lease.Tools.Any(t=>t.StartsWith(prefix,StringComparison.Ordinal) && !t.StartsWith(prefix+"approval:",StringComparison.Ordinal)))
                        lease.Tools.RemoveAll(t=>t.StartsWith(prefix+"approval:",StringComparison.Ordinal));
                }
                foreach(var activity in s.NativeCommands.Where(n=>n.Account==account && n.ToolKey==key)) activity.Completed=true;
                s.Revision++; return true;
            });
        }

        public void EndTurn(string account,string session,string turn,bool interrupted)
        {
            var key = TurnKey(session,turn);
            ledger.Update(s=>
            {
                foreach(var lease in s.Leases.Where(l=>l.Owner==account && l.Turns.Contains(key)))
                {
                    lease.Turns.Remove(key);
                    if(interrupted && lease.Tools.Any(t=>t.StartsWith(key+"|",StringComparison.Ordinal))) lease.Uncertain=true;
                }
                s.Revision++; return true;
            });
        }

        public void EndSession(string account,string session)
        {
            if(String.IsNullOrEmpty(session) || session.Contains("|")) throw new ArgumentException("Session identity is required.");
            var prefix=session+"|";
            ledger.Update(s=>
            {
                foreach(var lease in s.Leases.Where(l=>l.Owner==account)) lease.Turns.RemoveAll(t=>t.StartsWith(prefix,StringComparison.Ordinal));
                // SessionEnd closes model-turn activity, not tools, children,
                // pending payloads, native jobs, uncertainty, or ownership.
                s.Revision++;return true;
            });
        }

        internal bool ReconcileTerminalTurns(long revision,string account,IEnumerable<string> terminalKeys,Func<bool> sourceStillCurrent)
        {return ReconcileCompletedActivity(revision,account,new ActivitySet {Turns=new HashSet<string>(terminalKeys,StringComparer.Ordinal)},sourceStillCurrent);}

        internal bool ReconcileCompletedActivity(long revision,string account,ActivitySet completed,Func<bool> sourceStillCurrent,Func<NativeCommandActivity,bool> nativeQuiescent=null)
        {
            if(completed==null || !completed.Valid() || sourceStillCurrent==null)
                throw new ArgumentException("Exact activity identities and a current metadata source are required.");
            return ledger.Update(s=>
            {
                if(s.Revision!=revision || !sourceStillCurrent()) return false;
                var removed=0;
                foreach(var lease in s.Leases.Where(l=>l.Owner==account)) removed+=lease.Turns.RemoveAll(completed.Turns.Contains);
                foreach(var task in s.CommandTasks.Where(t=>t.Account==account && t.Protocol==CommandTask.EnrollmentProtocol && t.ProvedEmpty &&
                    !t.ToolKey.Split('|')[2].StartsWith("approval:",StringComparison.Ordinal) && completed.Commands.Contains(t.ToolKey)))
                    foreach(var lease in s.Leases.Where(l=>l.Owner==account && String.Equals(l.Root,task.Root,StringComparison.OrdinalIgnoreCase)))
                        if(lease.Tools.Remove(task.ToolKey)) removed++;
                if(nativeQuiescent!=null)
                    foreach(var activity in s.NativeCommands.Where(n=>n.Account==account && !n.Completed && completed.Commands.Contains(n.ToolKey)))
                    {
                        if(!nativeQuiescent(activity.Copy())) continue;
                        foreach(var lease in s.Leases.Where(l=>l.Owner==account && String.Equals(l.Root,activity.Root,StringComparison.OrdinalIgnoreCase)))
                            if(lease.Tools.Remove(activity.ToolKey))
                            {
                                activity.Completed=true;removed++;
                                var prefix=activity.ToolKey.Substring(0,activity.ToolKey.LastIndexOf('|')+1);
                                if(!lease.Tools.Any(k=>k.StartsWith(prefix,StringComparison.Ordinal) && !k.StartsWith(prefix+"approval:",StringComparison.Ordinal)))
                                    removed+=lease.Tools.RemoveAll(k=>k==prefix+"approval:Bash");
                            }
                    }
                // Exact terminal command status AND persisted native-empty
                // proof are required. Uncorrelated approval markers, other
                // tools, children, uncertainty, and ownership stay unchanged.
                if(removed>0) s.Revision++;
                return removed>0;
            });
        }

        public void ChildActivity(string account,string session,string turn,string child,bool active)
        {
            var key = TurnKey(session,turn);
            if(String.IsNullOrEmpty(child)) throw new ArgumentException("Child identity is missing.");
            ledger.Update(s=>
            {
                var group = s.Leases.Where(l=>l.Owner==account && (l.Turns.Contains(key) || l.Children.Contains(key+"|"+child))).ToList();
                if(active && group.Count==0) throw new InvalidOperationException("The child has no recorded owner turn.");
                foreach(var lease in group) { if(active) { if(!lease.Children.Contains(key+"|"+child)) lease.Children.Add(key+"|"+child); } else lease.Children.Remove(key+"|"+child); }
                s.Revision++; return true;
            });
        }

        public void RequestHandoff(string root,string owner,string target)
        {
            var physical = CheckoutPolicy.ResolveRoot(root);
            ledger.Update(s=> { CheckoutPolicy.RequestHandoff(s.Leases,physical,owner,target); s.Revision++; return true; });
        }

        public void CancelHandoff(string root,string owner)
        {
            var physical = CheckoutPolicy.ResolveRoot(root);
            ledger.Update(s=> { CheckoutPolicy.CancelHandoff(s.Leases,physical,owner); s.Revision++; return true; });
        }

        // The handoff caller must supply a fresh OS process proof collected
        // inside this transaction, not a cached UI status or a heartbeat age.
        public void CompleteHandoff(string root,string target,Func<bool> verifyIdle)
        {
            var physical = CheckoutPolicy.ResolveRoot(root);
            ledger.Update(s=>
            {
                var group=s.Leases.Where(l=>CheckoutPolicy.Overlaps(l.Root,physical)).ToList();
                if(group.Any(l=>l.Turns.Count>0 || l.Tools.Count>0 || l.Children.Count>0 || l.Uncertain)) throw new InvalidOperationException("Work or unverified activity still exists. The checkout remains with its current owner.");
                if(s.CommandTasks.Any(t=>CheckoutPolicy.Overlaps(t.Root,physical) && !t.Resolved)) throw new InvalidOperationException("A command is pending enrollment, running, or unverified. The checkout remains with its current owner.");
                CheckoutPolicy.CompleteHandoff(s.Leases,physical,target,verifyIdle()); s.Revision++; return true;
            });
        }

        private static string TurnKey(string session,string turn)
        {
            if(String.IsNullOrEmpty(session) || String.IsNullOrEmpty(turn) || session.Contains("|") || turn.Contains("|")) throw new ArgumentException("Session and turn identities are required.");
            return session+"|"+turn;
        }
        private static string ToolKey(string session,string turn,string tool)
        {
            if(String.IsNullOrEmpty(tool) || tool.Contains("|")) throw new ArgumentException("Tool identity is required.");
            return TurnKey(session,turn)+"|"+tool;
        }
    }
}
