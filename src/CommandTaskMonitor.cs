using System;
using System.Collections.Generic;
using System.Linq;

namespace CodexDock
{
    // Completion packets only wake reconciliation. Empty proof is always a
    // fresh kernel query persisted by the coordinator before handle cleanup.
    internal sealed class CommandTaskMonitor : IDisposable
    {
        private readonly OwnershipCoordinator coordinator;
        private readonly JobCompletionPort notifications=new JobCompletionPort();
        private readonly Dictionary<string,ProcessGroup> watching=new Dictionary<string,ProcessGroup>();
        private ulong nextKey=1;
        public CommandTaskMonitor(OwnershipCoordinator coordinator) {this.coordinator=coordinator;}
        public Dictionary<string,string> Reconcile()
        {
            var problems=new Dictionary<string,string>();
            var state=coordinator.Read();var tasks=state.CommandTasks;
            foreach(var task in tasks)
            {
                try
                {
                    if(task.State=="pending") {problems[task.Id]="Waiting for verified shell enrollment.";continue;}
                    if(task.State=="tracking")
                    {
                        ProcessGroup group;
                        if(!watching.TryGetValue(task.Id,out group))
                        {
                            var reference=task.Reference;
                            group=ProcessGroup.CopyFromProcess(reference.HolderPid,reference.HolderStartedUtcTicks,reference.Handle);
                            try {group.AssociateNotifications(notifications,nextKey++);watching.Add(task.Id,group);}
                            catch {group.Dispose();throw;}
                        }
                        if(group.ProcessIds().Count!=0) continue;
                        coordinator.ProveCommandEmpty(task.Id);
                        task.State="empty";
                    }
                    if(task.State=="empty") coordinator.ReleaseCommandReference(task.Id);
                    if(task.State=="releasing") problems[task.Id]="Empty proof is saved; interrupted handle cleanup needs review.";
                    if(task.ProvedEmpty) EnrollmentExchange.CleanupCompleted(task.WorkingDirectory,task.Id);
                    if(task.State=="cancelled" && !state.Leases.Any(l=>l.Tools.Contains(task.ToolKey)))
                        EnrollmentExchange.CleanupCompleted(task.WorkingDirectory,task.Id);
                    ProcessGroup completed;
                    if(watching.TryGetValue(task.Id,out completed)) {watching.Remove(task.Id);completed.Dispose();}
                }
                catch(Exception error) {problems[task.Id]=error.Message;}
            }
            var active=new HashSet<string>(tasks.Where(t=>t.State=="tracking").Select(t=>t.Id));
            foreach(var id in watching.Keys.Where(id=>!active.Contains(id)).ToArray()) {watching[id].Dispose();watching.Remove(id);}
            return problems;
        }
        public void Wait(int milliseconds) {notifications.Wait(milliseconds);}
        public bool ConsumeNotifications()
        {
            var observed=false;
            // Bound each drain so a stream of process events cannot starve
            // hook IPC. Packets never establish completion by themselves.
            for(var i=0;i<256;i++) {var note=notifications.Wait(0);if(note==null) break;observed|=!note.Wake;}
            return observed;
        }
        public void Dispose() {foreach(var group in watching.Values) group.Dispose();watching.Clear();notifications.Dispose();}
    }
}
