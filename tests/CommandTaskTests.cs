using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using CodexDock;

internal static class CommandTaskTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name)
    {bool threw=false;try {action();}catch {threw=true;}Assert(threw,name);}
    private static Process Child()
    {
        return Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--monitor-child")
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true});
    }
    private static void Stop(Process child)
    {if(!child.HasExited) {child.StandardInput.WriteLine();child.StandardInput.Flush();if(!child.WaitForExit(3000)) throw new Exception("Command fixture did not stop.");}}

    public static int Run(string root,string folder)
    {
        checks=0;
        var stateRoot=Path.Combine(root,"command-pending");
        var coordinator=new OwnershipCoordinator(stateRoot);
        var ticket=coordinator.ReserveCommand("alpha",folder,"session","turn","tool","command text must not be stored");
        Assert(!File.ReadAllText(Path.Combine(stateRoot,"ownership.json")).Contains("command text must not be stored"),"Command ledger stores a digest, not command content");
        Assert(coordinator.ReserveCommand("alpha",folder,"session","turn","tool","command text must not be stored").Id==ticket.Id,"A retried pending reservation has the same ticket");
        var revision=coordinator.Read().Revision;
        Throws(()=>coordinator.ReserveCommand("alpha",folder,"session","turn","tool","different command"),"A changed command cannot reuse a reserved tool identity");
        Assert(coordinator.Read().Revision==revision,"Rejected reservation preserves the ledger");
        coordinator.AfterTool("alpha","session","turn","tool");coordinator.EndTurn("alpha","session","turn",false);
        coordinator.RequestHandoff(folder,"alpha","beta");
        var restarted=new OwnershipCoordinator(stateRoot);
        Throws(()=>restarted.CompleteHandoff(folder,"beta",()=>true),"A pending enrollment blocks handoff after both tool and turn completion");
        Throws(()=>restarted.ProveCommandEmpty(ticket.Id),"An unenrolled command cannot be declared empty");
        Throws(()=>restarted.CancelUndispatched(ticket.Id,0,0),"An old reservation without a withheld-payload protocol cannot be revoked");
        Assert(restarted.Read().Leases.Single().Owner=="alpha","Missing enrollment preserves the original owner across restart");

        var legacyRoot=Path.Combine(root,"command-migration");Directory.CreateDirectory(legacyRoot);
        var legacy=new OwnershipState {Schema=1};
        legacy.Leases.Add(new CheckoutLease {Root=Native.CanonicalDirectory(folder),Owner="legacy-owner",Uncertain=true});
        var oldJson=new JavaScriptSerializer();
        var oldFields=oldJson.Deserialize<System.Collections.Generic.Dictionary<string,object>>(oldJson.Serialize(legacy));oldFields.Remove("CommandTasks");
        File.WriteAllText(Path.Combine(legacyRoot,"ownership.json"),oldJson.Serialize(oldFields));
        var migrated=new OwnershipCoordinator(legacyRoot).Read();
        Assert(migrated.Schema==6 && migrated.Leases.Single().Owner=="legacy-owner" && migrated.Leases.Single().Uncertain,"Schema migration preserves prior ownership and uncertainty");

        var versionTwoRoot=Path.Combine(root,"command-v2-migration");Directory.CreateDirectory(versionTwoRoot);
        var versionTwo=coordinator.Read();versionTwo.Schema=2;
        File.WriteAllText(Path.Combine(versionTwoRoot,"ownership.json"),oldJson.Serialize(versionTwo));
        var migratedTwo=new OwnershipCoordinator(versionTwoRoot);
        Assert(migratedTwo.Read().Schema==6 && migratedTwo.Read().CommandTasks.Single().Protocol==null,"Version-2 migration preserves pending commands without inventing dispatch proof");
        Throws(()=>migratedTwo.CancelUndispatched(ticket.Id,0,0),"Migrated pending commands remain non-revocable barriers");

        var versionThreeRoot=Path.Combine(root,"command-v3-migration");Directory.CreateDirectory(versionThreeRoot);
        var versionThree=oldJson.Deserialize<System.Collections.Generic.Dictionary<string,object>>(oldJson.Serialize(coordinator.Read()));
        versionThree["Schema"]=3;versionThree.Remove("NativeCommands");
        File.WriteAllText(Path.Combine(versionThreeRoot,"ownership.json"),oldJson.Serialize(versionThree));
        var migratedThree=new OwnershipCoordinator(versionThreeRoot).Read();
        Assert(migratedThree.Schema==6 && migratedThree.NativeCommands.Count==0 && migratedThree.CommandTasks.Single().Id==ticket.Id,
            "Schema-3 migration retains existing execution reservations without inventing native startup proof");
        Assert(migratedThree.Leases.Single().Owner=="alpha" && migratedThree.Leases.Single().PendingTarget=="beta",
            "Schema-3 migration preserves the owner and pending handoff");

        using(var own=Process.GetCurrentProcess())
        {
            var cancelled=new OwnershipCoordinator(Path.Combine(root,"command-withheld"));
            var birth=own.StartTime.ToUniversalTime().Ticks;
            var withheld=cancelled.ReserveCommand("alpha",folder,"withheld","turn","tool","not dispatched",own.Id,birth);
            Throws(()=>cancelled.ReserveCommand("alpha",folder,"withheld","turn","tool","not dispatched"),"A legacy caller cannot reuse another broker's reservation");
            Throws(()=>cancelled.CancelUndispatched(withheld.Id,own.Id,birth+1),"Revocation rejects a different broker creation identity");
            cancelled.CancelUndispatched(withheld.Id,own.Id,birth);
            var proof=cancelled.Read().CommandTasks.Single();
            Assert(proof.Resolved && !proof.ProvedEmpty && proof.State=="cancelled" && proof.Reference==null,"Revocation records withheld source separately from a kernel-empty proof");
            cancelled.CancelUndispatched(withheld.Id,own.Id,birth);
            cancelled.RequestHandoff(folder,"alpha","beta");
            Throws(()=>cancelled.CompleteHandoff(folder,"beta",()=>true),"Withheld source does not erase active turn and tool barriers");
            cancelled.AfterTool("alpha","withheld","turn","tool");cancelled.EndTurn("alpha","withheld","turn",false);
            cancelled.CompleteHandoff(folder,"beta",()=>true);
            Assert(new OwnershipCoordinator(Path.Combine(root,"command-withheld")).Read().Leases.Single().Owner=="beta","Handoff accepts persistent no-dispatch proof after separate lifecycle completion");
            Throws(()=>cancelled.RecordCommandTracking(withheld.Id,new TaskJobReference {HolderPid=own.Id,HolderStartedUtcTicks=birth,Handle=1,ShellPid=own.Id+1,ShellStartedUtcTicks=birth}),"Revoked source cannot subsequently bind an enrollment reference");
        }

        using(var holder=Child())
        using(var shell=Child())
        using(var group=ProcessGroup.Create(null))
        {
            try
            {
                var liveRoot=Path.Combine(root,"command-live");
                coordinator=new OwnershipCoordinator(liveRoot);
                ticket=coordinator.ReserveCommand("alpha",folder,"live-session","live-turn","live-tool","Write-Output sample");
                group.Add(shell);
                var reference=new TaskJobReference {HolderPid=holder.Id,HolderStartedUtcTicks=holder.StartTime.ToUniversalTime().Ticks,Handle=group.KeepAliveIn(holder),ShellPid=shell.Id,ShellStartedUtcTicks=shell.StartTime.ToUniversalTime().Ticks};
                var wrong=new TaskJobReference {HolderPid=reference.HolderPid,HolderStartedUtcTicks=reference.HolderStartedUtcTicks+1,Handle=reference.Handle,ShellPid=reference.ShellPid,ShellStartedUtcTicks=reference.ShellStartedUtcTicks};
                Throws(()=>coordinator.RecordCommandTracking(ticket.Id,wrong),"A changed holder cannot bind tracking to the ticket");
                coordinator.RecordCommandTracking(ticket.Id,reference);
                Throws(()=>coordinator.ReserveCommand("alpha",folder,"live-session","live-turn","live-tool","Write-Output sample"),"An enrolled invocation cannot start a second time");
                coordinator.AfterTool("alpha","live-session","live-turn","live-tool");coordinator.EndTurn("alpha","live-session","live-turn",false);
                coordinator.RequestHandoff(folder,"alpha","beta");
                restarted=new OwnershipCoordinator(liveRoot);
                Throws(()=>restarted.ProveCommandEmpty(ticket.Id),"A kernel-active job cannot acquire an empty proof");
                Throws(()=>restarted.ReleaseCommandReference(ticket.Id),"An active tracking reference cannot be released");
                Throws(()=>restarted.CompleteHandoff(folder,"beta",()=>true),"Running command processes block transfer despite completed hooks");
                Stop(shell);
                var wait=Stopwatch.StartNew();while(group.ProcessIds().Count!=0 && wait.ElapsedMilliseconds<3000) System.Threading.Thread.Sleep(10);
                restarted.ProveCommandEmpty(ticket.Id);
                Assert(new OwnershipCoordinator(liveRoot).Read().CommandTasks.Single().ProvedEmpty,"Kernel-empty proof survives coordinator restart before handle cleanup");
                restarted.CompleteHandoff(folder,"beta",()=>true);
                Assert(restarted.Read().Leases.Single().Owner=="beta","Explicit handoff succeeds after persistent command empty proof");
                restarted.ReleaseCommandReference(ticket.Id);
                Assert(restarted.Read().CommandTasks.Single().State=="released","Reference cleanup is recorded after the empty proof");
                restarted.ReleaseCommandReference(ticket.Id);
                Throws(()=>{using(var stale=ProcessGroup.CopyFromProcess(reference.HolderPid,reference.HolderStartedUtcTicks,reference.Handle)) {}},"Released remote reference cannot be reused");

                // Simulate interruption after the durable release claim but
                // before closing the handle. Recovery must not blindly retry it.
                var saved=new JavaScriptSerializer().Deserialize<OwnershipState>(File.ReadAllText(Path.Combine(liveRoot,"ownership.json")));
                saved.CommandTasks[0].State="releasing";saved.CommandTasks[0].Reference.Handle=group.KeepAliveIn(holder);
                File.WriteAllText(Path.Combine(liveRoot,"ownership.json"),new JavaScriptSerializer().Serialize(saved));
                restarted=new OwnershipCoordinator(liveRoot);
                Throws(()=>restarted.ReleaseCommandReference(ticket.Id),"Interrupted cleanup never retries a potentially reused handle number");
                using(var retained=ProcessGroup.CopyFromProcess(holder.Id,reference.HolderStartedUtcTicks,saved.CommandTasks[0].Reference.Handle))
                    Assert(retained.ProcessIds().Count==0,"Refused cleanup leaves the retained object intact");
                group.ReleaseRetainedHandleWhenEmpty(holder.Id,reference.HolderStartedUtcTicks,saved.CommandTasks[0].Reference.Handle);
            }
            finally {Stop(shell);Stop(holder);}
        }
        return checks;
    }
}
