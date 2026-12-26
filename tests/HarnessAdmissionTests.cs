using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessAdmissionTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static NativeFenceRecord Source(string account)
    {return new NativeFenceRecord {Schema=1,ProfileId=account,Generation=Guid.NewGuid().ToString("N"),RuntimeStamp="controlled-runtime",
        RootPid=123,RootBirth=456,AdmissionClosedAtCreation=true};}
    public static int Run(string root)
    {
        checks=0;
        var state=Path.Combine(root,"harness-admission");var cwd=Path.Combine(root,"harness-admission-workspace");Directory.CreateDirectory(cwd);
        var coordinator=new OwnershipCoordinator(state);var source=Source("alpha");var thread=Guid.NewGuid().ToString();var request=Guid.NewGuid().ToString("N");
        var receipt=coordinator.ReserveHarnessTurn("alpha",cwd,thread,request,source,()=>true);
        var saved=coordinator.Read();
        Assert(saved.Schema==6 && saved.HarnessAdmissions.Count==1 && saved.Leases.Single().Turns.Single()==receipt.BarrierKey,
            "Admission persists its ownership barrier before any native turn identity exists");
        receipt.Root="C:\\forged\\";
        Assert(coordinator.Read().HarnessAdmissions.Single().Root!=receipt.Root,"A returned admission receipt cannot mutate persisted ownership");
        coordinator=new OwnershipCoordinator(state);receipt=coordinator.Read().HarnessAdmissions.Single();
        Assert(receipt.RequestId==request && receipt.ScopeGeneration==source.Generation && receipt.TurnId==null,
            "Broker restart preserves exact pending admission and source identity");
        var duplicate=coordinator.ReserveHarnessTurn("alpha",cwd,thread,request,source,()=>true);
        Assert(duplicate.RequestId==request && coordinator.Read().HarnessAdmissions.Count==1,"Repeating a receipt lookup cannot create a second reservation");
        Throws(()=>coordinator.ReserveHarnessTurn("alpha",cwd,"other-thread",request,source,()=>true),"A request nonce cannot be reused for another native thread");
        Throws(()=>coordinator.ReserveHarnessTurn("alpha",cwd,thread,Guid.NewGuid().ToString("N"),source,()=>true),
            "An unresolved start prevents ambiguous concurrent admission for the same chat");
        coordinator.EndSession("alpha",thread);
        Assert(coordinator.Read().Leases.Single().Turns.Contains(receipt.BarrierKey),"Native SessionEnd cannot erase an unbound start request");
        Throws(()=>coordinator.EndSession("alpha","harness-admission:"+request),"Even a matching generic session operation cannot discard a typed admission barrier");
        coordinator.RequestHandoff(cwd,"alpha","beta");var idleCalls=0;
        Throws(()=>coordinator.CompleteHandoff(cwd,"beta",()=>{idleCalls++;return true;}),"An accepted request blocks handoff before turn/started arrives");
        Assert(idleCalls==0 && coordinator.Read().Leases.Single().Owner=="alpha","A pending admission cannot be replaced with a kernel-idle callback");
        Throws(()=>coordinator.ReserveHarnessTurn("alpha",cwd,"new-thread",Guid.NewGuid().ToString("N"),source,()=>true),
            "Pending handoff blocks the old owner's new start reservations");
        Throws(()=>coordinator.ReserveHarnessTurn("beta",cwd,"new-thread",Guid.NewGuid().ToString("N"),Source("beta"),()=>true),
            "The target cannot reserve overlapping work before ownership transfers");
        var revision=coordinator.Read().Revision;var turn=Guid.NewGuid().ToString();
        Throws(()=>coordinator.BindHarnessTurn(receipt,turn,()=>false),"Source loss leaves an accepted start unverified");
        Assert(coordinator.Read().Revision==revision && coordinator.Read().Leases.Single().Turns.Contains(receipt.BarrierKey),
            "Failed source verification preserves the exact admission transaction");
        var changed=receipt.Copy();changed.ScopeGeneration=Guid.NewGuid().ToString("N");
        Throws(()=>coordinator.BindHarnessTurn(changed,turn,()=>true),"Another startup generation cannot bind an older admission");
        coordinator.BindHarnessTurn(receipt,turn,()=>true);
        saved=coordinator.Read();
        Assert(saved.Leases.Single().PendingTarget=="beta" && saved.Leases.Single().Turns.Single()==thread+"|"+turn && saved.HarnessAdmissions.Single().TurnId==turn,
            "A previously accepted request binds its exact model turn atomically during pending handoff");
        coordinator.BindHarnessTurn(receipt,turn,()=>true);
        Assert(coordinator.Read().Revision==saved.Revision,"Replayed matching lifecycle metadata does not create another model marker");
        Throws(()=>coordinator.BindHarnessTurn(receipt,"different-turn",()=>true),"One admission cannot bind two model turns");
        Throws(()=>coordinator.CompleteHandoff(cwd,"beta",()=>true),"Replacing admission with a model marker never exposes an idle gap");
        coordinator.EndTurn("alpha",thread,turn,false);coordinator.CompleteHandoff(cwd,"beta",()=>true);
        Assert(coordinator.Read().Leases.Single().Owner=="beta","Controlled terminal model proof permits atomic transfer after the reservation has bound");
        coordinator.BindHarnessTurn(receipt,turn,()=>true);
        Assert(coordinator.Read().Leases.Single().Owner=="beta" && coordinator.Read().Leases.Single().Turns.Count==0,
            "Replaying an old binding cannot restart work or reclaim transferred ownership");

        var unavailableRoot=Path.Combine(root,"harness-admission-unavailable");var unavailable=new OwnershipCoordinator(unavailableRoot);
        Throws(()=>unavailable.ReserveHarnessTurn("alpha",cwd,thread,Guid.NewGuid().ToString("N"),source,()=>false),"An unavailable source refuses admission before claiming a checkout");
        Assert(unavailable.Read().Leases.Count==0 && unavailable.Read().HarnessAdmissions.Count==0,"Failed admission cannot leave a partial lease or reservation");
        var legacyRoot=Path.Combine(root,"harness-admission-migration");Directory.CreateDirectory(legacyRoot);
        var legacy=new OwnershipState {Schema=4};legacy.Leases.Add(new CheckoutLease {Root=Native.CanonicalDirectory(cwd),Owner="legacy",Uncertain=true});
        var json=new JavaScriptSerializer();var legacyFields=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(json.Serialize(legacy));
        legacyFields.Remove("HarnessAdmissions");
        File.WriteAllText(Path.Combine(legacyRoot,"ownership.json"),json.Serialize(legacyFields));
        var migrated=new OwnershipCoordinator(legacyRoot).Read();
        Assert(migrated.Schema==6 && migrated.Leases.Single().Owner=="legacy" && migrated.Leases.Single().Uncertain && migrated.HarnessAdmissions.Count==0,
            "Version-four migration preserves old ownership and uncertainty without inventing admissions");

        var metadataRoot=Path.Combine(root,"harness-admission-metadata");var profiles=new ProfileStore(metadataRoot);var profile=profiles.Add("Alpha");
        var metadata=new OwnershipCoordinator(metadataRoot);metadata.ReserveHarnessTurn(profile.Id,cwd,thread,Guid.NewGuid().ToString("N"),Source(profile.Id),()=>true);
        var queried=false;
        using(var reconciler=new TurnReconciler(metadata,profiles,p=>{queried=true;throw new Exception("A reservation is not a native turn identity.");}))
        {
            reconciler.Tick();
            Assert(!queried && !reconciler.IsReading,"Pending admissions are not submitted as fabricated turn IDs to the native metadata reader");
            Assert(reconciler.Diagnostic!=null && metadata.Read().Leases.Single().Turns.Count==1,"Pending-start diagnostics preserve the admission barrier without claiming model completion");
        }

        var raceRoot=Path.Combine(root,"harness-admission-race");var a=new OwnershipCoordinator(raceRoot);var b=new OwnershipCoordinator(raceRoot);
        var alpha=Source("alpha");var beta=Source("beta");var winners=0;
        using(var start=new ManualResetEventSlim())
        {
            Action<OwnershipCoordinator,string,NativeFenceRecord> reserve=(c,account,s)=>{start.Wait();try {c.ReserveHarnessTurn(account,cwd,Guid.NewGuid().ToString(),Guid.NewGuid().ToString("N"),s,()=>true);Interlocked.Increment(ref winners);}catch(InvalidOperationException) {}};
            var first=Task.Run(()=>reserve(a,"alpha",alpha));var second=Task.Run(()=>reserve(b,"beta",beta));start.Set();
            if(!Task.WaitAll(new[]{first,second},10000)) throw new Exception("Admission race did not finish.");
        }
        Assert(winners==1 && a.Read().HarnessAdmissions.Count==1 && a.Read().Leases.Count==1,"Cross-account admission races produce one persisted owner and one reservation");
        return checks;
    }
}
