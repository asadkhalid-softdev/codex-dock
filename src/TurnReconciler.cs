using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CodexDock
{
    internal sealed class TurnCompletionSource
    {
        public IActivityCompletionReader Reader {get;set;}
        // Validate the captured profile/runtime/process identity at commit.
        public Func<bool> StillCurrent {get;set;}
        // A fresh kernel check at commit, combined with a live activity proof
        // captured by this source. Unknown state must return false or throw.
        public Func<NativeCommandActivity,bool> NativeCommandQuiescent {get;set;}
    }

    // Slow metadata reads never occupy the broker's hook/command dispatch loop.
    // Only that loop applies results, fenced by the original ledger revision.
    internal sealed class TurnReconciler : IDisposable
    {
        private readonly OwnershipCoordinator coordinator;
        private readonly ProfileStore profiles;
        private readonly Func<Profile,TurnCompletionSource> sourceFor;
        private readonly CancellationTokenSource cancellation=new CancellationTokenSource();
        private Task<Result> running;
        private DateTime next=DateTime.MinValue;
        private int accountIndex;
        private string failure;
        private bool pendingAdmission;
        private readonly Dictionary<string,HashSet<string>> unavailableByAccount=new Dictionary<string,HashSet<string>>();
        public string Diagnostic {get {return failure ?? (pendingAdmission ? "Some accepted work has not confirmed its native start. Its checkout ownership is preserved." : null) ?? (unavailableByAccount.Values.Any(keys=>keys.Count>0) ?
            "Some recorded model activity has no available completion metadata. Its checkout ownership is preserved." : null);}}
        internal bool IsReading {get {return running!=null;}}
        private sealed class Result
        {
            public long Revision;
            public string Account;
            public ActivitySet Completed;
            public Func<bool> StillCurrent;
            public Func<NativeCommandActivity,bool> NativeCommandQuiescent;
        }
        public TurnReconciler(OwnershipCoordinator coordinator,ProfileStore profiles,Func<Profile,TurnCompletionSource> sourceFor)
        {this.coordinator=coordinator;this.profiles=profiles;this.sourceFor=sourceFor;}
        public void Tick()
        {
            if(running!=null)
            {
                if(!running.IsCompleted) return;
                try
                {
                    var result=running.GetAwaiter().GetResult();
                    if(!result.StillCurrent()) throw new InvalidOperationException("The activity observation source changed.");
                    if(result.Completed.Turns.Count>0 || result.Completed.Commands.Count>0)
                        coordinator.ReconcileCompletedActivity(result.Revision,result.Account,result.Completed,result.StillCurrent,result.NativeCommandQuiescent);
                    unavailableByAccount[result.Account]=new HashSet<string>(result.Completed.UnavailableTurns);failure=null;
                }
                catch(Exception) {failure="Recorded activity completion could not be verified. Existing activity remains recorded.";}
                running=null;next=DateTime.UtcNow.AddSeconds(5);
            }
            if(sourceFor==null || DateTime.UtcNow<next || cancellation.IsCancellationRequested) return;
            var snapshot=coordinator.Read();
            var admissions=snapshot.HarnessAdmissions.Where(a=>a.Pending).ToList();pendingAdmission=admissions.Count>0;
            Func<CheckoutLease,IEnumerable<string>> modelTurns=lease=>lease.Turns.Except(admissions.Where(a=>a.Account==lease.Owner).Select(a=>a.BarrierKey));
            // A successful read of the other account must not hide an
            // unresolved session. Remove diagnostics only when their exact
            // recorded markers disappear or that account is observed again.
            foreach(var pair in unavailableByAccount)
                pair.Value.IntersectWith(snapshot.Leases.Where(l=>l.Owner==pair.Key).SelectMany(l=>l.Turns));
            var eligible=snapshot.CommandTasks.Where(t=>t.Protocol==CommandTask.EnrollmentProtocol && t.ProvedEmpty && !t.ToolKey.Split('|')[2].StartsWith("approval:",StringComparison.Ordinal) &&
                snapshot.Leases.Any(l=>l.Owner==t.Account && String.Equals(l.Root,t.Root,StringComparison.OrdinalIgnoreCase) && l.Tools.Contains(t.ToolKey))).ToList();
            var native=snapshot.NativeCommands.Where(n=>!n.Completed).ToList();
            var accounts=profiles.Read().Where(p=>snapshot.Leases.Any(l=>l.Owner==p.Id && modelTurns(l).Any()) || eligible.Any(t=>t.Account==p.Id) || native.Any(n=>n.Account==p.Id)).ToList();
            if(accounts.Count==0) {next=DateTime.UtcNow.AddSeconds(5);return;}
            var account=accounts[accountIndex++%accounts.Count];
            var request=new ActivitySet {Turns=new HashSet<string>(snapshot.Leases.Where(l=>l.Owner==account.Id).SelectMany(modelTurns)),
                Commands=new HashSet<string>(eligible.Where(t=>t.Account==account.Id).Select(t=>t.ToolKey).Concat(native.Where(n=>n.Account==account.Id).Select(n=>n.ToolKey)))};
            running=Task.Run(()=>
            {
                var source=sourceFor(account);
                if(source==null || source.Reader==null || source.StillCurrent==null) throw new InvalidOperationException("Missing verified turn source.");
                var completed=source.Reader.ReadActivity(new ActivitySet {Turns=new HashSet<string>(request.Turns),Commands=new HashSet<string>(request.Commands)},cancellation.Token);
                if(completed==null || !completed.Valid() || completed.Turns.Any(k=>!request.Turns.Contains(k)) || completed.Commands.Any(k=>!request.Commands.Contains(k)) ||
                    completed.UnavailableTurns.Any(k=>!request.Turns.Contains(k)))
                    throw new InvalidOperationException("Unexpected activity completion evidence.");
                return new Result {Revision=snapshot.Revision,Account=account.Id,Completed=completed,StillCurrent=source.StillCurrent,NativeCommandQuiescent=source.NativeCommandQuiescent};
            });
        }
        public void Dispose()
        {
            cancellation.Cancel();
            // The owned metadata process observes cancellation and exits. It
            // cannot commit anything: only Tick mutates the ledger.
            if(running==null) cancellation.Dispose();
            else running.ContinueWith(t=>{var ignored=t.Exception;cancellation.Dispose();},TaskScheduler.Default);
        }
    }
}
