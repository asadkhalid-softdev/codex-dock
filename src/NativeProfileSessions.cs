using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class NativeScopeCheckpoint
    {
        public NativeFenceRecord Scope {get;set;}
        public string GuardStamp {get;set;}
        public string MetadataCore {get;set;}
        public string MetadataCwd {get;set;}
        public DesktopRelayLaunch RelayLaunch {get;set;}
        // Monotonic proof from an already-verified observer of this exact job.
        // A missing root or a newly opened job name is never equivalent evidence.
        public bool KernelDrained {get;set;}
    }
    internal sealed class NativeSessionState
    {
        public int Schema {get;set;}
        public List<NativeScopeCheckpoint> Scopes {get;set;}
        public NativeSessionState() {Schema=1;Scopes=new List<NativeScopeCheckpoint>();}
    }

    // Owns observer handles only; account processes retain their native job
    // references. Disposing Dock never kills an account or its descendants.
    internal sealed class NativeProfileSessions : IDisposable
    {
        private readonly object gate=new object();
        private readonly ProfileStore profiles;
        private readonly string runtimeStamp;
        private readonly Func<Profile,string> requireGuardStamp;
        private readonly Func<bool> brokerRunning;
        private readonly Action<Profile,string> checkAdmission;
        private readonly AtomicJsonFile<NativeSessionState> journal;
        private readonly MachineLifetimeWitness machine;
        private readonly Dictionary<string,NativeRuntimeBinding> bindings=new Dictionary<string,NativeRuntimeBinding>();
        private readonly HashSet<string> launching=new HashSet<string>();
        private readonly Dictionary<string,ProcessGroup> observedGroups=new Dictionary<string,ProcessGroup>();
        private volatile bool disposed;

        public NativeProfileSessions(ProfileStore profiles,string runtimeStamp,Func<Profile,string> requireGuardStamp,Func<bool> brokerRunning,Action<Profile,string> checkAdmission=null,
            Func<MachineLifetimeObservation> machineObservation=null)
        {
            if(profiles==null || String.IsNullOrWhiteSpace(runtimeStamp) || requireGuardStamp==null || brokerRunning==null) throw new ArgumentException("Guarded startup needs a registry, runtime identity and active admission guard.");
            this.profiles=profiles;this.runtimeStamp=runtimeStamp;this.requireGuardStamp=requireGuardStamp;this.brokerRunning=brokerRunning;
            this.checkAdmission=checkAdmission;
            journal=new AtomicJsonFile<NativeSessionState>(Path.Combine(profiles.Root,"native-sessions.json"),Valid);
            machine=new MachineLifetimeWitness(profiles.Root,machineObservation);
            journal.Update(s=>{machine.Observe(s.Scopes.Select(v=>v.Scope));return true;});
        }
        private static bool Valid(NativeSessionState state)
        {
            if((state.Schema!=1 && state.Schema!=2 && state.Schema!=3) || state.Scopes==null || state.Scopes.Count>4096) return false;
            var generations=new HashSet<string>();
            foreach(var value in state.Scopes)
            {
                var s=value==null ? null : value.Scope;Guid generation;
                if(value!=null && value.KernelDrained && (state.Schema<3 || s==null || s.RootPid<=0)) return false;
                if(value!=null && value.RelayLaunch!=null && (s==null || state.Schema<2 || !DesktopRelayLaunchSettings.ValidShape(value.RelayLaunch,true) || value.RelayLaunch.ProfileId!=s.ProfileId || value.RelayLaunch.RuntimeStamp!=s.RuntimeStamp)) return false;
                if(s==null || s.Schema!=1 || String.IsNullOrWhiteSpace(s.ProfileId) || !Guid.TryParseExact(s.Generation,"N",out generation) || !generations.Add(s.Generation) ||
                    String.IsNullOrWhiteSpace(s.RuntimeStamp) || String.IsNullOrWhiteSpace(s.GroupName) || !s.AdmissionClosedAtCreation || s.Infrastructure==null ||
                    s.Infrastructure.Count>4096 || s.Infrastructure.Any(p=>p==null || p.Pid<=0 || p.Birth<=0) || s.Infrastructure.Select(p=>p.Pid).Distinct().Count()!=s.Infrastructure.Count ||
                    String.IsNullOrWhiteSpace(value.GuardStamp) || value.GuardStamp.Length>512 || String.IsNullOrWhiteSpace(value.MetadataCore) || !Path.IsPathRooted(value.MetadataCore) ||
                    String.IsNullOrWhiteSpace(value.MetadataCwd) || !Path.IsPathRooted(value.MetadataCwd)) return false;
                if(s.RootPid==0)
                {
                    if(s.RootBirth!=0 || s.EntryPid!=0 || s.EntryBirth!=0 || s.RetainedHandle!=0 || s.SealedBeforeFirstTool || s.Infrastructure.Count!=0) return false;
                }
                else if(s.RootPid<0 || s.RootBirth<=0 || s.EntryPid<=0 || s.EntryBirth<=0 || s.RetainedHandle<=0 ||
                    (s.SealedBeforeFirstTool ? !s.Infrastructure.Any(p=>p.Pid==s.RootPid && p.Birth==s.RootBirth) : s.Infrastructure.Count!=0)) return false;
            }
            return true;
        }
        private string Guard(Profile profile)
        {
            if(disposed || !brokerRunning()) throw new IOException("Dock's managed admission broker is unavailable.");
            var stamp=requireGuardStamp(profile);
            if(String.IsNullOrWhiteSpace(stamp) || stamp.Length>512) throw new IOException("Trusted managed hooks could not be verified.");
            return stamp;
        }
        private bool SameGuard(Profile profile,string expected)
        {try {return Guard(profile)==expected;}catch(Exception) {return false;}}
        private bool SameSource(Profile profile,string expected,DesktopRelayLaunch relay)
        {
            if(!SameGuard(profile,expected)) return false;
            try {if(relay!=null) DesktopRelayLaunchSettings.Verify(profiles,profile,runtimeStamp,relay);return true;}catch(Exception) {return false;}
        }
        private static T Copy<T>(T value)
        {var json=new JavaScriptSerializer {MaxJsonLength=16*1024*1024};return json.Deserialize<T>(json.Serialize(value));}
        private void Save(string generation,NativeFenceRecord source)
        {
            var copy=Copy(source);
            journal.Update(state=>{
                var saved=state.Scopes.SingleOrDefault(s=>s.Scope.Generation==generation);
                var compare=Copy(copy);if(saved!=null) compare.ObservationLost=saved.Scope.ObservationLost;
                if(saved==null || saved.KernelDrained || machine.Ended(saved.Scope) || copy.Generation!=generation || copy.ProfileId!=saved.Scope.ProfileId || copy.RuntimeStamp!=saved.Scope.RuntimeStamp || copy.GroupName!=saved.Scope.GroupName ||
                    (saved.Scope.RootPid!=0 && (copy.RootPid!=saved.Scope.RootPid || copy.RootBirth!=saved.Scope.RootBirth || copy.EntryPid!=saved.Scope.EntryPid ||
                        copy.EntryBirth!=saved.Scope.EntryBirth || copy.RetainedHandle!=saved.Scope.RetainedHandle)) || (saved.Scope.ObservationLost && !copy.ObservationLost) ||
                    (saved.Scope.SealedBeforeFirstTool && new JavaScriptSerializer().Serialize(saved.Scope)!=new JavaScriptSerializer().Serialize(compare)))
                    throw new IOException("The native startup checkpoint changed. Command admission remains blocked.");
                saved.Scope=copy;machine.Observe(state.Scopes.Select(v=>v.Scope));return true;
            });
        }
        private NativeRuntimeBinding Binding(Profile profile,ProcessGroup group,NativeExecutionFence fence,NativeScopeCheckpoint saved)
        {
            var relay=Copy(saved.RelayLaunch);
            return new NativeRuntimeBinding {Group=group,Fence=fence,GuardReady=()=>SameSource(profile,saved.GuardStamp,relay),
                MetadataCore=saved.MetadataCore,MetadataCwd=saved.MetadataCwd,PersistScope=record=>Save(saved.Scope.Generation,record),
                VerifyHistoricalKernelIdle=()=>VerifyHistoricalKernelIdle(profile.Id,saved.Scope.Generation),
                VerifyHistoricalCommandEnded=activity=>VerifyHistoricalCommandEnded(profile.Id,activity),
                CheckAdmission=checkAdmission==null ? null : new Action<string>(cwd=>checkAdmission(profile,cwd))};
        }
        private bool VerifyHistoricalCommandEnded(string profile,NativeCommandActivity activity)
        {
            if(!NativeCommandActivity.Valid(activity) || activity.Account!=profile) return false;
            lock(gate)
            {
                if(disposed) return false;
                return journal.Update(state=>{
                    var saved=state.Scopes.SingleOrDefault(s=>s.Scope.ProfileId==profile && s.Scope.Generation==activity.ScopeGeneration);
                    return saved!=null && saved.Scope.RootPid==activity.ProfilePid && saved.Scope.RootBirth==activity.ProfileBirth &&
                        saved.Scope.RuntimeStamp==activity.RuntimeStamp && (saved.KernelDrained || machine.Ended(saved.Scope));
                });
            }
        }
        private bool VerifyHistoricalKernelIdle(string profileId,string currentGeneration)
        {
            lock(gate)
            {
                if(disposed) throw new ObjectDisposedException("NativeProfileSessions");
                return journal.Update(state=>{
                    var machineEnded=machine.ReadEnded();
                    var current=state.Scopes.SingleOrDefault(s=>s.Scope.Generation==currentGeneration && s.Scope.ProfileId==profileId);
                    if(current==null || current.KernelDrained || machineEnded(current.Scope)) throw new IOException("The current native lifetime checkpoint is unavailable.");
                    foreach(var saved in state.Scopes.Where(s=>s.Scope.ProfileId==profileId && s.Scope.Generation!=currentGeneration && !s.KernelDrained && !machineEnded(s.Scope)))
                    {
                        ProcessGroup group;
                        if(saved.Scope.RootPid<=0 || !observedGroups.TryGetValue(saved.Scope.Generation,out group))
                            throw new IOException("An earlier account lifetime has no verified observer or saved empty-group proof. Ownership remains unchanged.");
                        if(group.Name!=saved.Scope.GroupName || group.ExistingAssignmentUsed || group.NativeLaunches>1)
                            throw new IOException("An earlier account process group changed. Ownership remains unchanged.");
                        // Keep the original job handle throughout the read and
                        // durable checkpoint. Reopening its name after root exit
                        // could identify a different, newly created empty job.
                        if(group.ProcessIds().Count!=0) return false;
                        saved.KernelDrained=true;state.Schema=3;
                    }
                    return true;
                });
            }
        }
        private void CheckpointEmptyObservedGroups()
        {
            // Called while holding gate, before retiring/closing any observer.
            // Save positive evidence even when no handoff has been requested.
            journal.Update(state=>{
                foreach(var saved in state.Scopes.Where(s=>!s.KernelDrained && s.Scope.RootPid>0))
                {
                    ProcessGroup group;
                    if(!observedGroups.TryGetValue(saved.Scope.Generation,out group)) continue;
                    if(group.Name!=saved.Scope.GroupName || group.ExistingAssignmentUsed || group.NativeLaunches>1) continue;
                    if(group.ProcessIds().Count==0) {saved.KernelDrained=true;state.Schema=3;}
                }
                machine.Observe(state.Scopes.Select(v=>v.Scope));
                return true;
            });
        }
        // A whole-account shutdown proof, not an exemption for persistent
        // providers. The original verified job handles (or their durable
        // empty checkpoints) must cover every recorded account generation.
        // Logical ledger barriers remain independent and are never cleared.
        internal bool VerifyStoppedAccount(Profile profile,string cwd,bool refreshTrust)
        {
            if(refreshTrust && checkAdmission!=null) checkAdmission(profile,cwd ?? profiles.Root);
            lock(gate)
            {
                var stamp=Guard(profile);
                if(launching.Contains(profile.Id) || DesktopRuntime.Inventory().Any(i=>DesktopRuntime.Matches(profile,i))) return false;
                return journal.Update(state=>{
                    var machineEnded=machine.ReadEnded();
                    var scopes=state.Scopes.Where(s=>s.Scope.ProfileId==profile.Id).ToArray();
                    if(scopes.Length==0) return false; // Absence is not a shutdown receipt.
                    foreach(var saved in scopes)
                    {
                        if(machineEnded(saved.Scope)) continue;
                        if(saved.Scope.RootPid<=0 || saved.Scope.ObservationLost || saved.GuardStamp!=stamp) return false;
                        if(saved.KernelDrained) continue;
                        ProcessGroup group;
                        if(saved.Scope.RuntimeStamp!=runtimeStamp || !observedGroups.TryGetValue(saved.Scope.Generation,out group) ||
                            group.Name!=saved.Scope.GroupName || group.ExistingAssignmentUsed || group.NativeLaunches>1) return false;
                        if(group.ProcessIds().Count!=0) return false;
                        // Retain this exact handle through the durable save.
                        // An empty job cannot subsequently create descendants.
                        saved.KernelDrained=true;state.Schema=3;
                    }
                    return true;
                });
            }
        }
        public NativeRuntimeBinding GetBinding(Profile profile)
        {
            lock(gate)
            {
                if(disposed) throw new ObjectDisposedException("NativeProfileSessions");
                NativeRuntimeBinding existing;
                if(bindings.TryGetValue(profile.Id,out existing))
                {
                    var source=existing.Fence.Export();
                    if(Native.ProcessAlive(source.RootPid,source.RootBirth)) return existing;
                    bindings.Remove(profile.Id); // Its exact job observer remains in observedGroups.
                    CheckpointEmptyObservedGroups();
                }
                if(launching.Contains(profile.Id)) return null;
                var matching=DesktopRuntime.Inventory().Where(i=>DesktopRuntime.Matches(profile,i)).ToList();
                if(matching.Count>1) throw new IOException("Native account discovery is ambiguous.");
                if(matching.Count==1)
                {
                    Recover(profile,matching[0].Pid,Native.ProcessStartedUtcTicks(matching[0].Pid));
                    return bindings[profile.Id];
                }
                return null;
            }
        }
        public void Recover(Profile profile,int pid,long birth)
        {
            lock(gate)
            {
                if(bindings.ContainsKey(profile.Id)) throw new IOException("A native account connection is already registered.");
                var saved=journal.Update(state=>Copy(state.Scopes.SingleOrDefault(s=>s.Scope.ProfileId==profile.Id && s.Scope.RootPid==pid && s.Scope.RootBirth==birth)));
                if(saved==null || saved.KernelDrained || machine.Ended(saved.Scope) || saved.Scope.ObservationLost || saved.Scope.RuntimeStamp!=runtimeStamp) throw new IOException("This open account has no matching guarded startup record. Reopen it through Dock after hook setup.");
                if(checkAdmission!=null) checkAdmission(profile,profiles.Root);
                var stamp=Guard(profile);
                if(saved.GuardStamp!=stamp) throw new IOException("The account's managed hook registration changed.");
                if(saved.RelayLaunch!=null) DesktopRelayLaunchSettings.Verify(profiles,profile,runtimeStamp,saved.RelayLaunch);
                ProcessGroup group;var alreadyObserved=observedGroups.TryGetValue(saved.Scope.Generation,out group);
                if(!alreadyObserved) group=ProcessGroup.Open(saved.Scope.GroupName);
                try
                {
                    if(!saved.Scope.SealedBeforeFirstTool && new OwnershipCoordinator(profiles.Root).Read().NativeCommands.Any(n=>n.ScopeGeneration==saved.Scope.Generation))
                        throw new IOException("Native activity exists without a saved infrastructure seal. Ownership remains unchanged.");
                    var fence=NativeExecutionFence.Restore(group,saved.Scope,profile.Id,runtimeStamp,()=>SameSource(profile,stamp,saved.RelayLaunch),!saved.Scope.SealedBeforeFirstTool);
                    bindings.Add(profile.Id,Binding(profile,group,fence,saved));
                    if(!alreadyObserved) observedGroups.Add(saved.Scope.Generation,group);
                }
                catch {if(!alreadyObserved) group.Dispose();throw;}
            }
        }
        // Called inside DesktopRuntime's existing two-account launch mutex.
        public void Launch(Profile profile,string exe,List<DesktopInstance> instances)
        {
            DesktopRuntime.CheckCapacity(profile,instances);DesktopRuntime.CheckCompatibility(exe);
            if(instances.Any(i=>DesktopRuntime.Matches(profile,i))) throw new IOException("This account is already open. Restore its saved connection rather than launching a duplicate.");
            var start=DesktopRuntime.LaunchSettings(profile,exe);
            var relay=DesktopRelayLaunchSettings.Apply(profiles,profile,runtimeStamp,start);
            LaunchTracked(profile,start,entry=>{
                var clock=Stopwatch.StartNew();
                while(clock.ElapsedMilliseconds<15000)
                {
                    var found=DesktopRuntime.Inventory().Where(i=>DesktopRuntime.Matches(profile,i)).ToList();
                    if(found.Count>1) throw new IOException("Native account discovery is ambiguous. Surviving processes were left running.");
                    if(found.Count==1 && found[0].Windows.Count>0) return found[0].Pid;
                    Thread.Sleep(150);
                }
                throw new IOException("The guarded account window did not appear. No untracked retry was attempted.");
            },Path.Combine(Path.GetDirectoryName(exe),"resources","codex.exe"),profiles.Root,relay);
        }
        // The same creation path is exercised with bounded native fixtures;
        // normal startup optionally captures the explicit beta relay selection.
        internal void LaunchTracked(Profile profile,ProcessStartInfo start,Func<Process,int> discoverRoot,string metadataCore,string metadataCwd,DesktopRelayLaunch relay=null)
        {
            lock(gate)
            {
                NativeRuntimeBinding prior;
                if(bindings.TryGetValue(profile.Id,out prior))
                {
                    var source=prior.Fence.Export();
                    if(!Native.ProcessAlive(source.RootPid,source.RootBirth))
                    {bindings.Remove(profile.Id);CheckpointEmptyObservedGroups();} // Keep its observer; never erase old activity.
                }
                if(bindings.ContainsKey(profile.Id)) throw new IOException("The account already has a native startup connection.");
                if(!launching.Add(profile.Id)) throw new IOException("This account is already starting.");
            }
            // A startup hook must be able to query readiness and fail closed
            // immediately. Never hold the binding lock while Desktop starts.
            try
            {
                if(checkAdmission!=null) checkAdmission(profile,profiles.Root);
                var stamp=Guard(profile);
                relay=Copy(relay);
                if(relay!=null) DesktopRelayLaunchSettings.Verify(profiles,profile,runtimeStamp,relay);
                var group=ProcessGroup.Create("Local\\CodexDock.ManagedProfile."+Guid.NewGuid().ToString("N"));
                try
                {
                    var fence=NativeExecutionFence.BeginGuardedStartup(group,profile.Id,runtimeStamp,()=>SameSource(profile,stamp,relay),()=>true);
                    var saved=new NativeScopeCheckpoint {Scope=fence.Export(),GuardStamp=stamp,MetadataCore=Path.GetFullPath(metadataCore),MetadataCwd=Path.GetFullPath(metadataCwd),RelayLaunch=relay};
                    journal.Update(state=>{if(relay!=null && state.Schema<2) state.Schema=2;state.Scopes.Add(Copy(saved));machine.Observe(state.Scopes.Select(v=>v.Scope));return true;});
                    using(var entry=JobProcess.Start(start,group))
                    {
                        var pid=discoverRoot(entry);var birth=Native.ProcessStartedUtcTicks(pid);
                        var retained=group.KeepAliveIn(pid,birth);
                        fence.BindRoot(entry,pid,birth,retained);
                        Save(saved.Scope.Generation,fence.Export());
                        var binding=Binding(profile,group,fence,saved);
                        lock(gate)
                        {
                            if(disposed) throw new IOException("Dock stopped during account startup. Surviving work was left running.");
                            bindings.Add(profile.Id,binding);
                            observedGroups.Add(saved.Scope.Generation,group);
                        }
                    }
                }
                catch {group.Dispose();throw;}
            }
            finally {lock(gate) launching.Remove(profile.Id);}
        }
        public void Dispose()
        {
            lock(gate)
            {
                if(disposed) return;disposed=true;
                // Failure preserves unknown historical state; disposal must
                // still close only Dock's observer handles and never stop work.
                try {CheckpointEmptyObservedGroups();}catch(Exception) {}
                bindings.Clear();
                foreach(var group in observedGroups.Values) group.Dispose();observedGroups.Clear();
            }
        }
    }
}
