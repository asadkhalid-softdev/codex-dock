using System;
using System.Collections.Generic;
using System.IO;

namespace CodexDock
{
    // Supplied only by the launch/registration path after verifying required
    // trusted hooks and runtime/account identity. Qualification descriptors do
    // not produce bindings. GuardReady must remain false on unknown state.
    internal sealed class NativeRuntimeBinding
    {
        public ProcessGroup Group {get;set;}
        public NativeExecutionFence Fence {get;set;}
        public Func<bool> GuardReady {get;set;}
        public string MetadataCore {get;set;}
        public string MetadataCwd {get;set;}
        // Save the sealed source before any tool can receive admission. If
        // this fails, retry/restart must not infer that execution was tracked.
        public Action<NativeFenceRecord> PersistScope {get;set;}
        public Action<string> CheckAdmission {get;set;}
        // Must cover live logical work and prevent new managed admission across
        // every native execution/provider path. Qualification-only snapshots
        // and hook-marker absence cannot supply this proof.
        public Func<string,bool> VerifyHarnessIdle {get;set;}
        // Must cover every earlier native startup generation for this account.
        // The current job cannot establish that an old orphan has finished.
        public Func<bool> VerifyHistoricalKernelIdle {get;set;}
        // A terminal command from an older generation still needs its exact
        // ended lifetime; current-generation idleness cannot substitute for it.
        public Func<NativeCommandActivity,bool> VerifyHistoricalCommandEnded {get;set;}
        // The qualified launch path must pin the exact relay PID/birth and
        // immutable component identity. Mere native-job membership is not enough.
        public Func<int,long,bool> VerifyHarnessPeer {get;set;}
    }
    internal sealed class HarnessAdmissionSource
    {
        public NativeFenceRecord Record {get;set;}
        public Func<bool> StillCurrent {get;set;}
    }
    internal sealed class NativeOwnershipRuntime : INativeCommandTracking,INativeActivityInspection
    {
        private readonly Func<Profile,NativeRuntimeBinding> bindingFor;
        private readonly Func<Profile,NativeRuntimeBinding,IActivityCompletionReader> readerFor;
        private readonly Func<Profile,string,bool,bool> verifyStoppedFor;
        public NativeOwnershipRuntime(Func<Profile,NativeRuntimeBinding> bindingFor,Func<Profile,NativeRuntimeBinding,IActivityCompletionReader> readerFor=null,
            Func<Profile,string,bool,bool> verifyStoppedFor=null)
        {if(bindingFor==null) throw new ArgumentNullException("bindingFor");this.bindingFor=bindingFor;this.readerFor=readerFor;this.verifyStoppedFor=verifyStoppedFor;}
        private bool Stopped(Profile profile,string root,bool refreshTrust)
        {return verifyStoppedFor!=null && bindingFor(profile)==null && verifyStoppedFor(profile,root,refreshTrust);}
        private NativeRuntimeBinding Binding(Profile profile)
        {
            var value=bindingFor(profile);
            if(value==null || value.Group==null || value.Fence==null || value.GuardReady==null)
                throw new IOException("This account has no verified guarded startup connection. Reopen it through Dock after completing hook setup.");
            if(!value.GuardReady())
            {
                value.Fence.Invalidate();
                try {if(value.PersistScope!=null) value.PersistScope(value.Fence.Export());}catch(Exception) {}
                throw new IOException("The managed admission guard changed. The native startup connection must be re-established before more work can start.");
            }
            value.Fence.VerifyIdentity();
            var record=value.Fence.Export();
            if(record.ProfileId!=profile.Id || record.GroupName!=value.Group.Name) throw new IOException("The account's native tracking identity changed.");
            return value;
        }
        public void RequireReady(Profile profile) {Binding(profile);}
        public void RequireHandoffSource(Profile profile) {if(!Stopped(profile,null,false)) Binding(profile);}
        public NativeKernelActivity InspectActivity(Profile profile)
        {
            try {return Stopped(profile,null,false) ? new NativeKernelActivity {Verified=true,Work=new NativeProcessIdentity[0],Diagnostic="All tracked account processes have exited."} : Binding(profile).Fence.Read();}
            catch(Exception) {return new NativeKernelActivity {Verified=false,Work=new NativeProcessIdentity[0],Diagnostic="Account process activity could not be verified."};}
        }
        public HarnessAdmissionSource AdmissionSource(Profile profile,int peerPid,string cwd,bool refreshTrust)
        {
            var binding=Binding(profile);var birth=Native.ProcessStartedUtcTicks(peerPid);
            if(birth<=0 || !binding.Group.ProcessIds().Contains(peerPid) || binding.VerifyHarnessPeer==null || !binding.VerifyHarnessPeer(peerPid,birth))
                throw new IOException("This caller is not the account's qualified harness admission connection.");
            if(refreshTrust) CheckAdmission(binding,cwd);
            var captured=binding.Fence.Export();
            return new HarnessAdmissionSource {Record=binding.Fence.Export(),StillCurrent=()=>{
                try
                {
                    var current=Binding(profile);var record=current.Fence.Export();
                    return Object.ReferenceEquals(current,binding) && Native.ProcessStartedUtcTicks(peerPid)==birth &&
                        current.Group.ProcessIds().Contains(peerPid) && current.VerifyHarnessPeer!=null && current.VerifyHarnessPeer(peerPid,birth) &&
                        record.Generation==captured.Generation && record.RootPid==captured.RootPid && record.RootBirth==captured.RootBirth && record.RuntimeStamp==captured.RuntimeStamp;
                }
                catch(Exception) {return false;}
            }};
        }
        public void VerifyHookSource(Profile profile,Dictionary<string,object> input,int peerPid)
        {
            var binding=Binding(profile);
            if(peerPid<=0 || Native.ProcessStartedUtcTicks(peerPid)<=0 || !binding.Group.ProcessIds().Contains(peerPid))
                throw new IOException("The hook did not originate in this account's tracked process group.");
            var hook=HookDispatcher.Field(input,"hook_event_name");
            if(hook=="UserPromptSubmit" || hook=="PreToolUse" || hook=="PermissionRequest") CheckAdmission(binding,HookDispatcher.Field(input,"cwd"));
        }
        private static void CheckAdmission(NativeRuntimeBinding binding,string cwd)
        {
            if(binding.CheckAdmission==null) return; // Controlled fixtures supply a static guard.
            try {binding.CheckAdmission(cwd);}
            catch(HookGuardChanged)
            {
                binding.Fence.Invalidate();
                try {if(binding.PersistScope!=null) binding.PersistScope(binding.Fence.Export());}catch(Exception) {}
                throw;
            }
        }
        public void VerifyHandoff(Profile source,Profile target,string root)
        {
            // Refresh effective trust outside the ownership ledger lock. The
            // final transaction still checks source/guard identity and kernel
            // activity synchronously; no cached idle result is substituted.
            if(!Stopped(source,root,true)) CheckAdmission(Binding(source),root);
            CheckAdmission(Binding(target),root);
        }
        public NativeFenceRecord BeforeTool(Profile profile,Dictionary<string,object> input,int peerPid)
        {
            VerifyHookSource(profile,input,peerPid);
            var binding=Binding(profile);binding.Fence.BeforeFirstManagedTool();
            var record=binding.Fence.Export();
            if(binding.PersistScope==null) throw new IOException("Native startup tracking has no persistent checkpoint writer.");
            binding.PersistScope(record);
            return record;
        }
        public bool VerifyIdle(Profile profile,string root)
        {
            // This branch requires every account process to have exited. It
            // never substitutes provider readiness for live harness coverage.
            if(Stopped(profile,root,false)) return true;
            var binding=Binding(profile);
            if(binding.VerifyHarnessIdle==null)
                throw new IOException("Complete native harness activity and admission coverage is not qualified for this account. Ownership remains unchanged.");
            if(binding.VerifyHistoricalKernelIdle==null)
                throw new IOException("Historical native lifetime coverage is unavailable for this account. Ownership remains unchanged.");
            // Ledger markers and a fresh kernel-empty result are independent
            // requirements; neither proves that an unhooked model is idle.
            return binding.VerifyHarnessIdle(root) && binding.VerifyHistoricalKernelIdle() && Binding(profile)==binding && binding.Fence.Read().KernelQuiescent;
        }
        public TurnCompletionSource CompletionSource(Profile profile)
        {
            var binding=Binding(profile);var captured=binding.Fence.Export();
            if(readerFor==null && (String.IsNullOrEmpty(binding.MetadataCore) || String.IsNullOrEmpty(binding.MetadataCwd) ||
                RuntimeCompatibility.Hash(binding.MetadataCore)!=RuntimeCompatibility.CoreHash)) throw new IOException("The pinned metadata reader runtime is unavailable.");
            return new TurnCompletionSource {
                Reader=readerFor==null ? new AppServerTurnReader(binding.MetadataCore,AccountIdentity.Home(profile),binding.MetadataCwd,!profile.IsDefault) : readerFor(profile,binding),
                StillCurrent=()=>{
                    try {var current=Binding(profile);return Object.ReferenceEquals(current,binding) && current.Fence.Export().Generation==captured.Generation;}
                    catch(Exception) {return false;}
                },
                NativeCommandQuiescent=activity=>{
                    try
                    {
                        var current=Binding(profile);
                        if(!Object.ReferenceEquals(current,binding) || !NativeCommandActivity.Valid(activity) || activity.Account!=profile.Id) return false;
                        if(activity.ScopeGeneration!=captured.Generation)
                            return current.VerifyHistoricalCommandEnded!=null && current.VerifyHistoricalCommandEnded(activity);
                        return
                            activity.ProfilePid==captured.RootPid && activity.ProfileBirth==captured.RootBirth && activity.RuntimeStamp==captured.RuntimeStamp &&
                            current.Fence.Read().KernelQuiescent;
                    }
                    catch(Exception) {return false;}
                }};
        }
    }
}
