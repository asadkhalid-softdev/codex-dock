using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class ProviderStateTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    internal static ProfileStore Profiles(string directory)
    {
        var profiles=new ProfileStore(directory);
        profiles.Update(state=>{
            foreach(var account in new[]{"alpha","beta"}) if(!state.Profiles.Any(p=>p.Id==account)) state.Profiles.Add(new Profile {Id=account,Name=account,
                Root=Path.Combine(directory,"profiles",account),WebDirectory=Path.Combine(directory,"profiles",account,"web")});
            return true;
        });
        return profiles;
    }
    private static void RenameDenied(string path)
    {
        var original=path.TrimEnd('\\');var moved=original+"-fixture-move";var denied=false;
        try {Directory.Move(original,moved);}catch(IOException) {denied=true;}catch(UnauthorizedAccessException) {denied=true;}
        finally {if(Directory.Exists(moved)) Directory.Move(moved,original);}
        Assert(denied,"An acquired state lease pins directory/ancestor against rename: "+Path.GetFileName(original));
    }
    internal static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"provider-registration");var profiles=Profiles(directory);
        var coordinator=new OwnershipCoordinator(directory);var store=new ProviderStateStore(profiles);
        Assert(coordinator.Read().Schema==6 && coordinator.Read().ProviderStates.Count==0,"A registry without provider reservations stays compatible with schema 6.");
        Throws(()=>store.Prepare("unregistered"),"State cannot be allocated for an unknown account.");
        var alpha=store.Prepare("alpha");
        Assert(alpha.Phase=="ready" && ProviderStatePolicy.Valid(alpha) && coordinator.Read().Schema==7,"Preparing a registered account creates a validated ready state and advances the namespace schema.");
        Assert(coordinator.Read().ProviderStates.Count==1 && coordinator.Read().ProviderStates.Single().Same(alpha),"The durable reservation matches the actual prepared namespace.");
        var beta=store.Prepare("beta");
        Assert(alpha.Root!=beta.Root && alpha.RestrictingSid!=beta.RestrictingSid && alpha.DirectoryIdentity!=beta.DirectoryIdentity,"Two accounts have separate state objects and restricting SIDs.");
        File.WriteAllText(Path.Combine(alpha.Root,"retained.txt"),"persisted account state");
        var reopened=new ProviderStateStore(new ProfileStore(directory));var again=reopened.Prepare("alpha");
        Assert(again.Same(alpha) && File.ReadAllText(Path.Combine(again.Root,"retained.txt"))=="persisted account state","Reopening preserves state, generation, SID and directory identity.");
        again.RestrictingSid=beta.RestrictingSid;
        Assert(coordinator.Read().ProviderStates.Single(p=>p.Account=="alpha").Same(alpha),"A caller-owned result cannot mutate the persisted registration.");
        using(var lease=reopened.Acquire("alpha"))
        {
            Assert(lease.Registration.Same(alpha),"An acquired lifetime lease carries the exact registration.");
            RenameDenied(alpha.Root);RenameDenied(Path.GetDirectoryName(alpha.Root.TrimEnd('\\')));
            RenameDenied(Path.GetDirectoryName(Path.GetDirectoryName(alpha.Root.TrimEnd('\\'))));
            RenameDenied(Path.Combine(directory,"provider-state"));RenameDenied(directory);
        }
        Throws(()=>coordinator.BeginTurn("alpha",alpha.Root,"fixture","own-state"),"Even the owning account cannot start a project in provider state.");
        Throws(()=>coordinator.BeginTurn("beta",alpha.Root,"fixture","other-state"),"Another account cannot claim provider state as a project.");
        Throws(()=>coordinator.BeforeTool("beta",alpha.Root,"fixture","tool","tool"),"Tool admission cannot create a checkout inside provider state.");
        Throws(()=>coordinator.ReserveCommand("beta",alpha.Root,"fixture","command","tool","fixture"),"Command reservation cannot claim provider state.");
        Throws(()=>coordinator.BeginTurn("beta",Path.Combine(directory,"provider-state"),"fixture","ancestor"),"A project ancestor cannot contain reserved provider state.");
        var project=Path.Combine(root,"provider-project");Directory.CreateDirectory(project);
        coordinator.BeginTurn("beta",project,"fixture","project");
        Assert(coordinator.Read().Leases.Single().Owner=="beta","A separate physical project still admits managed work.");
        var source=new NativeFenceRecord {Schema=1,ProfileId="alpha",Generation=Guid.NewGuid().ToString("N"),RuntimeStamp="fixture",RootPid=123,RootBirth=456,AdmissionClosedAtCreation=true};
        Throws(()=>coordinator.ReserveHarnessThread("alpha",alpha.Root,"provisional",source,()=>true),"Provisional frontend admission cannot reserve provider state.");
        Throws(()=>coordinator.ReserveHarnessTurn("alpha",alpha.Root,"chat","turn",source,()=>true),"Existing-chat frontend admission cannot reserve provider state.");
        var wrong=alpha.Copy();wrong.RestrictingSid=beta.RestrictingSid;
        Throws(()=>ProviderStateAccess.Acquire(directory,wrong),"One account cannot acquire a state object using the other restricting SID.");
        wrong=alpha.Copy();wrong.Root=beta.Root;
        Throws(()=>ProviderStateAccess.Acquire(directory,wrong),"A changed account/root binding is rejected.");
        var permissions=Directory.GetAccessControl(alpha.Root,AccessControlSections.Access|AccessControlSections.Owner);
        var changed=Directory.GetAccessControl(alpha.Root);changed.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-1-0"),FileSystemRights.ReadAndExecute,AccessControlType.Allow));
        Directory.SetAccessControl(alpha.Root,changed);
        try {Throws(()=>reopened.Prepare("alpha"),"Changed ready-state permissions are rejected without automatic repair.");}
        finally
        {
            var restored=new DirectorySecurity();
            restored.SetSecurityDescriptorSddlForm(permissions.GetSecurityDescriptorSddlForm(AccessControlSections.Access|AccessControlSections.Owner),AccessControlSections.Access|AccessControlSections.Owner);
            Directory.SetAccessControl(alpha.Root,restored);
        }
        var original=alpha.Root.TrimEnd('\\');var displaced=original+"-displaced";
        Directory.Move(original,displaced);
        try
        {
            Throws(()=>reopened.Prepare("alpha"),"Missing initialized state is not silently replaced.");
            Assert(!Directory.Exists(original),"A failed reopen leaves the missing path untouched.");
            Directory.CreateDirectory(original);
            Throws(()=>reopened.Acquire("alpha"),"A different directory object at the same path cannot inherit the registration.");
        }
        finally {if(Directory.Exists(original)) Directory.Delete(original);Directory.Move(displaced,original);}
        Assert(reopened.Prepare("alpha").Same(alpha),"Restoring the original object preserves the registration.");
        var pendingDirectory=Path.Combine(root,"provider-interrupted");var pendingProfiles=Profiles(pendingDirectory);var pendingCoordinator=new OwnershipCoordinator(pendingDirectory);
        bool created;var pending=pendingCoordinator.ReserveProviderState("alpha",out created);
        Assert(created && pending.Phase=="preparing","A durable namespace reservation precedes filesystem preparation.");
        Throws(()=>new ProviderStateStore(pendingProfiles).Prepare("alpha"),"An interrupted preparation cannot silently allocate a replacement generation.");
        Assert(!Directory.Exists(pending.Root) && pendingCoordinator.Read().ProviderStates.Single().Same(pending),"Unfinished state and its reservation survive another store instance.");
        Directory.CreateDirectory(Path.Combine(pendingDirectory,"provider-state"));
        Throws(()=>pendingCoordinator.BeginTurn("beta",Path.Combine(pendingDirectory,"provider-state"),"fixture","pending"),"A pending reservation already blocks conflicting checkout admission.");
        var stale=pending.Copy();stale.Generation=Guid.NewGuid().ToString("N");
        Throws(()=>pendingCoordinator.CompleteProviderState(stale,"00000001:0000000000000001"),"A changed preparation receipt cannot complete another reservation.");
        Throws(()=>pendingCoordinator.CompleteProviderState(pending,"invalid"),"Invalid native directory identity rolls back completion.");
        Assert(pendingCoordinator.Read().ProviderStates.Single().Phase=="preparing","Failed completion preserves pending state.");
        var state=pendingCoordinator.Read();var json=new JavaScriptSerializer();
        var ledger=Path.Combine(pendingDirectory,"ownership.json");state.Schema=6;File.WriteAllText(ledger,json.Serialize(state));
        Throws(()=>new OwnershipCoordinator(pendingDirectory),"A schema-6 record cannot carry provider reservations old readers might drop.");
        state.Schema=7;state.ProviderStates.Clear();File.WriteAllText(ledger,json.Serialize(state));
        Throws(()=>new OwnershipCoordinator(pendingDirectory),"Schema 7 cannot silently lose all initialized provider reservations.");
        var raceProject=Path.Combine(root,"provider-race-project");var raceRegistry=Path.Combine(raceProject,"dock");Profiles(raceRegistry);
        var first=new OwnershipCoordinator(raceRegistry);var second=new OwnershipCoordinator(raceRegistry);var wins=0;
        using(var start=new ManualResetEventSlim(false))
        {
            var allocation=Task.Run(()=>{start.Wait();try {bool added;first.ReserveProviderState("alpha",out added);if(added) Interlocked.Increment(ref wins);}catch(IOException) {}});
            var admission=Task.Run(()=>{start.Wait();try {second.BeginTurn("beta",raceProject,"fixture","racing");Interlocked.Increment(ref wins);}catch(IOException) {}});
            start.Set();Task.WaitAll(allocation,admission);
        }
        var race=first.Read();
        Assert(wins==1 && !(race.ProviderStates.Count>0 && race.Leases.Count>0),"Concurrent namespace allocation and overlapping project admission have exactly one winner.");
        return checks;
    }
}
