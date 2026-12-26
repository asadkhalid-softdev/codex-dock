using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace CodexDock
{
    internal sealed class NativeProcessIdentity
    {
        public int Pid {get;set;}
        public long Birth {get;set;}
    }
    internal sealed class NativeFenceRecord
    {
        public int Schema {get;set;}
        public string ProfileId {get;set;}
        public string Generation {get;set;}
        public string RuntimeStamp {get;set;}
        public string GroupName {get;set;}
        public int RootPid {get;set;}
        public long RootBirth {get;set;}
        public long RetainedHandle {get;set;}
        public int EntryPid {get;set;}
        public long EntryBirth {get;set;}
        public bool AdmissionClosedAtCreation {get;set;}
        public bool SealedBeforeFirstTool {get;set;}
        public bool ObservationLost {get;set;}
        public List<NativeProcessIdentity> Infrastructure {get;set;}
    }
    internal sealed class NativeKernelActivity
    {
        public bool Verified {get;set;}
        public NativeProcessIdentity[] Work {get;set;}
        public string Diagnostic {get;set;}
        // This is one input to handoff. Native model/approval activity and the
        // ownership ledger must independently pass a fresh transaction check.
        public bool KernelQuiescent {get {return Verified && Work!=null && Work.Length==0;}}
    }

    // Lifecycle primitive for a guarded cold start. Its creator must have the
    // required trusted fail-closed hooks active before launching the profile.
    // It cannot promote an already-running qualification profile: creation must
    // happen against a fresh empty job, before any account process starts.
    // The launcher/broker integration still has to supply that admission gate.
    internal sealed class NativeExecutionFence
    {
        private readonly object gate=new object();
        private readonly ProcessGroup group;
        private readonly Func<bool> guardActive,executionAdmissionClosed;
        private readonly NativeFenceRecord record;
        private NativeExecutionFence(ProcessGroup group,NativeFenceRecord record,Func<bool> guardActive,Func<bool> executionAdmissionClosed)
        {this.group=group;this.record=record;this.guardActive=guardActive;this.executionAdmissionClosed=executionAdmissionClosed;}
        public static NativeExecutionFence BeginGuardedStartup(ProcessGroup group,string profile,string runtimeStamp,Func<bool> guardActive,Func<bool> executionAdmissionClosed)
        {
            if(group==null || !group.NewlyCreated || group.NativeLaunches!=0 || group.ExistingAssignmentUsed || String.IsNullOrEmpty(group.Name) || group.ProcessIds().Count!=0 ||
                String.IsNullOrEmpty(profile) || String.IsNullOrEmpty(runtimeStamp) || guardActive==null || executionAdmissionClosed==null ||
                !guardActive() || !executionAdmissionClosed()) throw new IOException("Native tracking must begin before profile startup with managed execution admission closed.");
            return new NativeExecutionFence(group,new NativeFenceRecord {Schema=1,ProfileId=profile,Generation=Guid.NewGuid().ToString("N"),
                RuntimeStamp=runtimeStamp,GroupName=group.Name,AdmissionClosedAtCreation=true,Infrastructure=new List<NativeProcessIdentity>()},guardActive,executionAdmissionClosed);
        }
        public void BindRoot(Process launchEntry,int pid,long birth,long retainedHandle)
        {
            lock(gate)
            {
                if(record.RootPid!=0 || record.SealedBeforeFirstTool || record.ObservationLost || !guardActive() || !executionAdmissionClosed())
                    throw new IOException("The guarded startup identity cannot be replaced.");
                int entryPid;long entryBirth;
                if(!JobProcess.FirstCreationReceipt(launchEntry,group,out entryPid,out entryBirth)) throw new IOException("The account was not created by this guarded launch. Existing processes cannot be retroactively enrolled.");
                group.VerifyRetainedHandle(pid,birth,retainedHandle);
                if(!group.ProcessIds().Contains(pid)) throw new IOException("The account root is outside its native group.");
                record.RootPid=pid;record.RootBirth=birth;record.RetainedHandle=retainedHandle;
                record.EntryPid=entryPid;record.EntryBirth=entryBirth;
            }
        }
        private void RequireRoot()
        {
            if(record.RootPid<=0 || record.RootBirth<=0 || record.ObservationLost) throw new IOException("Native startup tracking is incomplete or lost.");
            if(group.ExistingAssignmentUsed || group.NativeLaunches>1) {record.ObservationLost=true;throw new IOException("The native startup group was reused or received an existing process. Ownership remains unchanged.");}
            if(!guardActive()) {record.ObservationLost=true;throw new IOException("The managed admission guard changed. Ownership remains unchanged.");}
            group.VerifyRetainedHandle(record.RootPid,record.RootBirth,record.RetainedHandle);
        }
        private List<NativeProcessIdentity> Snapshot()
        {
            RequireRoot();
            for(var attempt=0;attempt<3;attempt++)
            {
                var ids=group.ProcessIds();
                if(ids.Count>4096 || !ids.Contains(record.RootPid)) throw new IOException("Native process membership is unavailable or excessive.");
                var handles=new List<IDisposable>();var observed=new List<NativeProcessIdentity>();
                try
                {
                    // Pin the process objects through both membership reads so
                    // a PID cannot silently refer to another process in between.
                    foreach(var pid in ids) {long birth;handles.Add(ProcessGroup.OpenMemberIdentity(pid,out birth));observed.Add(new NativeProcessIdentity {Pid=pid,Birth=birth});}
                    var after=group.ProcessIds();
                    if(ids.Count==after.Count && new HashSet<int>(ids).SetEquals(after)) {RequireRoot();return observed;}
                }
                catch(System.ComponentModel.Win32Exception) {}
                catch(IOException) {}
                finally {foreach(var handle in handles) handle.Dispose();}
            }
            throw new IOException("Native process membership changed while it was being identified. Ownership remains unchanged.");
        }
        public void BeforeFirstManagedTool()
        {
            lock(gate)
            {
                RequireRoot();
                if(record.SealedBeforeFirstTool) return; // Never expand a seal around later work.
                if(!executionAdmissionClosed()) {record.ObservationLost=true;throw new IOException("A managed command may already have started. The infrastructure baseline cannot be inferred.");}
                record.Infrastructure=Snapshot();record.SealedBeforeFirstTool=true;
            }
        }
        public NativeKernelActivity Read()
        {
            lock(gate)
            {
                try
                {
                    RequireRoot();
                    if(!record.SealedBeforeFirstTool) throw new IOException("Native startup infrastructure has not been sealed before managed execution.");
                    var baseline=record.Infrastructure.ToDictionary(p=>p.Pid,p=>p.Birth);
                    var work=Snapshot().Where(p=>!baseline.ContainsKey(p.Pid) || baseline[p.Pid]!=p.Birth).ToArray();
                    return new NativeKernelActivity {Verified=true,Work=work,Diagnostic=work.Length==0 ? null : "Native command or descendant processes are still running."};
                }
                catch(Exception) {return new NativeKernelActivity {Verified=false,Work=new NativeProcessIdentity[0],Diagnostic="Native lifetime proof is unavailable. Ownership remains unchanged."};}
            }
        }
        internal void VerifyIdentity() {lock(gate) RequireRoot();}
        internal void Invalidate() {lock(gate) record.ObservationLost=true;}
        public NativeFenceRecord Export()
        {
            lock(gate) return new NativeFenceRecord {Schema=record.Schema,ProfileId=record.ProfileId,Generation=record.Generation,RuntimeStamp=record.RuntimeStamp,
                GroupName=record.GroupName,RootPid=record.RootPid,RootBirth=record.RootBirth,RetainedHandle=record.RetainedHandle,
                EntryPid=record.EntryPid,EntryBirth=record.EntryBirth,
                AdmissionClosedAtCreation=record.AdmissionClosedAtCreation,SealedBeforeFirstTool=record.SealedBeforeFirstTool,ObservationLost=record.ObservationLost,
                Infrastructure=record.Infrastructure.Select(p=>new NativeProcessIdentity {Pid=p.Pid,Birth=p.Birth}).ToList()};
        }
        public static NativeExecutionFence Restore(ProcessGroup group,NativeFenceRecord saved,string profile,string runtimeStamp,Func<bool> guardActive,bool admissionNeverOpened=false)
        {
            Guid generation;
            if(group==null || saved==null || saved.Schema!=1 || saved.ProfileId!=profile || saved.RuntimeStamp!=runtimeStamp || saved.GroupName!=group.Name ||
                !Guid.TryParseExact(saved.Generation,"N",out generation) || !saved.AdmissionClosedAtCreation || saved.ObservationLost ||
                saved.RootPid<=0 || saved.RootBirth<=0 || saved.EntryPid<=0 || saved.EntryBirth<=0 || saved.RetainedHandle<=0 || saved.Infrastructure==null || saved.Infrastructure.Count>4096 ||
                saved.Infrastructure.Any(p=>p==null || p.Pid<=0 || p.Birth<=0) || saved.Infrastructure.Select(p=>p.Pid).Distinct().Count()!=saved.Infrastructure.Count ||
                (saved.SealedBeforeFirstTool ? !saved.Infrastructure.Any(p=>p.Pid==saved.RootPid && p.Birth==saved.RootBirth) : !admissionNeverOpened || saved.Infrastructure.Count!=0) ||
                guardActive==null || !guardActive())
                throw new IOException("The saved native admission/lifetime proof is incomplete or from a different runtime.");
            // Copy before holding any caller-owned DTO. Consumers must not be
            // able to expand infrastructure by mutating the saved record later.
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            var copy=json.Deserialize<NativeFenceRecord>(json.Serialize(saved));
            // Only the journal's write-before-admission protocol may restore
            // an unsealed source. Standalone qualification descriptors cannot.
            var fence=new NativeExecutionFence(group,copy,guardActive,()=>admissionNeverOpened && !copy.SealedBeforeFirstTool);
            fence.RequireRoot();return fence;
        }
    }
}
