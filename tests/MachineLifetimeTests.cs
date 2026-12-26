using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class MachineLifetimeTests
{
    private sealed class NoCompletionReader : IActivityCompletionReader
    {public ActivitySet ReadActivity(ActivitySet request,CancellationToken cancellation) {return new ActivitySet();}}
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static MachineLifetimeObservation Sample(uint boot,ulong uptime)
    {return new MachineLifetimeObservation {Source=NativeMachineLifetime.Source,Installation=new string('a',64),BootSequence=boot,UptimeMilliseconds=uptime};}
    private static NativeFenceRecord Scope(string account)
    {return new NativeFenceRecord {Schema=1,ProfileId=account,Generation=Guid.NewGuid().ToString("N"),RuntimeStamp="old-runtime",GroupName="Local\\CodexDock.RestartFixture."+Guid.NewGuid().ToString("N"),AdmissionClosedAtCreation=true,Infrastructure=new List<NativeProcessIdentity>()};}
    public static int Run(string root)
    {
        checks=0;
        if (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","") as string=="26300")
        {
            var first=NativeMachineLifetime.Read();var second=NativeMachineLifetime.Read();
            Assert(MachineLifetimeWitness.ValidObservation(first) && first.Source==NativeMachineLifetime.Source,"The qualified native boot reader returns a bounded valid observation.");
            Assert(first.Installation==second.Installation && first.BootSequence==second.BootSequence && first.UptimeMilliseconds<=second.UptimeMilliseconds,
                "Native boot/installation identity is stable and the Win32 64-bit uptime does not regress.");
        }
        else
        {
            try { NativeMachineLifetime.Read(); throw new Exception("Unexpected support for an unqualified Windows build."); }
            catch(IOException ex) { Assert(ex.Message=="Unsupported Windows restart metadata layout.","Unqualified Windows build rejects the native boot layout."); }
        }
        var before=Sample(67,10000);
        Assert(!MachineLifetimeWitness.Restarted(before,Sample(67,11000)),"An app restart, sleep, or greater same-boot uptime cannot prove a machine restart.");
        Assert(!MachineLifetimeWitness.Restarted(before,Sample(67,200)),"A regressed uptime without an advanced boot sequence cannot prove restart.");
        Assert(!MachineLifetimeWitness.Restarted(before,Sample(68,11000)),"An advanced boot sequence without reset uptime remains unqualified.");
        Assert(!MachineLifetimeWitness.Restarted(before,Sample(66,200)),"A regressed or wrapped boot sequence cannot prove restart.");
        Assert(MachineLifetimeWitness.Restarted(before,Sample(68,200)),"Matching-installation boot advancement plus reset uptime supplies the bounded restart contract.");
        var other=Sample(68,200);other.Installation=new string('b',64);
        Assert(!MachineLifetimeWitness.Restarted(before,other),"Another installation cannot retire this machine's old process lifetime.");
        other=Sample(68,200);other.Source="unqualified-reader";
        Assert(!MachineLifetimeWitness.Restarted(before,other),"An unqualified reader cannot supply a restart boundary.");
        other=Sample(68,200);other.Installation="invalid";
        Assert(!MachineLifetimeWitness.Restarted(before,other) && !MachineLifetimeWitness.Restarted(null,before),"Missing/malformed installation evidence remains unknown.");
        var directory=Path.Combine(root,"machine-lifetime");Directory.CreateDirectory(directory);
        var sample=Sample(67,10000);var scope=Scope("source");var later=Scope("source");
        var journal=new MachineLifetimeWitness(directory,()=>sample);
        journal.Observe(new[]{scope});
        Assert(!journal.Ended(scope),"The first observation does not retrospectively declare an unknown lifetime ended.");
        sample=Sample(67,12000);journal.Observe(new[]{scope});
        Assert(!journal.Ended(scope),"Later same-boot observations remain nonterminal.");
        sample=Sample(68,200);journal.Observe(new[]{later});
        Assert(!journal.Ended(scope) && !journal.Ended(later),"An unobserved scope is not silently retired when a different scope is first recorded.");
        journal.Observe(new[]{scope,later});
        Assert(journal.Ended(scope) && !journal.Ended(later),"A verified boundary retires only the exact previously witnessed lifetime.");
        var readback=new MachineLifetimeWitness(directory,()=>Sample(68,300));
        Assert(readback.Ended(scope),"The positive restart receipt survives a companion restart.");
        var wrong=Scope("other");wrong.Generation=scope.Generation;wrong.GroupName=scope.GroupName;wrong.RuntimeStamp=scope.RuntimeStamp;
        Assert(!readback.Ended(wrong),"An account cannot borrow another account's restart receipt.");
        wrong=Scope(scope.ProfileId);wrong.Generation=scope.Generation;wrong.RuntimeStamp=scope.RuntimeStamp;
        Assert(!readback.Ended(wrong),"A matching generation with another native group cannot reuse the receipt.");
        wrong=Scope(scope.ProfileId);wrong.Generation=scope.Generation;wrong.GroupName=scope.GroupName;
        wrong.RuntimeStamp="changed-runtime";
        Assert(!readback.Ended(wrong) && !readback.Ended(null) && !readback.Ended(new NativeFenceRecord()),"Wrong runtime and incomplete source identities cannot reuse a receipt.");
        sample.Installation=new string('c',64);sample.BootSequence=999;sample.UptimeMilliseconds=1;
        Assert(readback.Ended(scope),"Mutating a caller-owned observation cannot change the saved receipt.");
        readback.Observe(new[]{wrong});
        Assert(readback.Diagnostic!=null && readback.Ended(scope),"Changing a recorded lifetime's identity preserves its original receipt and reports uncertainty.");
        var path=Path.Combine(directory,"machine-lifetimes.json");
        var saved=new JavaScriptSerializer().Deserialize<MachineLifetimeState>(File.ReadAllText(path));
        saved.Scopes.Single(s=>s.After!=null).After.BootSequence=67;
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(saved));
        Assert(!readback.Ended(scope),"A malformed saved boundary cannot authorize historical lifetime closure.");
        File.Delete(path);readback.Observe(new[]{scope});
        Assert(!File.Exists(path) && !readback.Ended(scope),"A missing initialized witness file is not recreated to erase missing history.");
        SamplingOrder(root);
        Recovery(root);
        return checks;
    }
    private static void SamplingOrder(string root)
    {
        var directory=Path.Combine(root,"machine-sampling-order");Directory.CreateDirectory(directory);var scope=Scope("source");
        using(var entered=new ManualResetEvent(false))
        using(var release=new ManualResetEvent(false))
        using(var secondEntered=new ManualResetEvent(false))
        {
            var first=new MachineLifetimeWitness(directory,()=>{entered.Set();if(!release.WaitOne(1500)) throw new IOException("Fixture clock was not released.");return Sample(67,1000);});
            var second=new MachineLifetimeWitness(directory,()=>{secondEntered.Set();return Sample(67,2000);});
            var a=new Thread(()=>first.Observe(new[]{scope}));var b=new Thread(()=>second.Observe(new[]{scope}));
            a.Start();Assert(entered.WaitOne(1500),"The first serialized clock sample was reached.");b.Start();
            try {Assert(!secondEntered.WaitOne(100),"Another observer cannot sample before it acquires the witness transaction.");}
            finally {release.Set();a.Join(3000);b.Join(3000);}
            Assert(secondEntered.WaitOne(0) && first.Diagnostic==null && second.Diagnostic==null && !second.Ended(scope),
                "Serialized same-boot observations cannot overtake each other and impersonate a restart.");
        }
    }
    private static NativeRuntimeBinding Launch(NativeProfileSessions sessions,Profile profile,string directory)
    {
        Directory.CreateDirectory(directory);var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        sessions.LaunchTracked(profile,new ProcessStartInfo(exe,"--native-history-root "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true},p=>{
            var clock=Stopwatch.StartNew();while(!File.Exists(Path.Combine(directory,"ready")) && clock.ElapsedMilliseconds<8000) Thread.Sleep(10);
            if(!File.Exists(Path.Combine(directory,"ready"))) throw new IOException("The restart-recovery fixture did not start.");return p.Id;
        },exe,directory);
        var binding=sessions.GetBinding(profile);binding.Fence.BeforeFirstManagedTool();binding.PersistScope(binding.Fence.Export());return binding;
    }
    private static void Recovery(string root)
    {
        var directory=Path.Combine(root,"machine-native-recovery");Directory.CreateDirectory(directory);
        var sourceDirectory=Path.Combine(directory,"source");var targetDirectory=Path.Combine(directory,"target");
        var profiles=new ProfileStore(Path.Combine(directory,"profiles"));var source=profiles.Add("Source");var target=profiles.Add("Target");
        var legacy=Scope(source.Id);legacy.ObservationLost=true;
        var oldCommandScope=Scope(source.Id);oldCommandScope.RootPid=321;oldCommandScope.RootBirth=1000000000;
        oldCommandScope.EntryPid=321;oldCommandScope.EntryBirth=1000000000;oldCommandScope.RetainedHandle=123;oldCommandScope.SealedBeforeFirstTool=true;
        oldCommandScope.Infrastructure.Add(new NativeProcessIdentity {Pid=321,Birth=1000000000});
        var state=new NativeSessionState();state.Scopes.Add(new NativeScopeCheckpoint {Scope=legacy,GuardStamp="old-trust",MetadataCore=System.Reflection.Assembly.GetExecutingAssembly().Location,MetadataCwd=directory});
        state.Scopes.Add(new NativeScopeCheckpoint {Scope=oldCommandScope,GuardStamp="old-trust",MetadataCore=System.Reflection.Assembly.GetExecutingAssembly().Location,MetadataCwd=directory});
        var nativePath=Path.Combine(profiles.Root,"native-sessions.json");File.WriteAllText(nativePath,new JavaScriptSerializer().Serialize(state));
        var sample=Sample(67,10000);
        Func<NativeProfileSessions> open=()=>new NativeProfileSessions(profiles,"new-runtime",p=>"new-trust",()=>true,(p,cwd)=>{},()=>sample);
        NativeProfileSessions sessions=open();Process sourceRoot=null,targetRoot=null;
        try
        {
            var ownership=new OwnershipCoordinator(profiles.Root);ownership.BeginTurn(source.Id,directory,"old-session","old-turn");
            ownership.BeforeNativeCommand(source.Id,directory,"old-session","old-turn","old-tool",oldCommandScope);
            var recorded=File.ReadAllText(Path.Combine(profiles.Root,"ownership.json"));
            Assert(!sessions.VerifyStoppedAccount(source,directory,false),"Recording a witness cannot waive an incomplete old startup or guard gap on the same boot.");
            sessions.Dispose();sample=Sample(68,200);sessions=open();
            Assert(sessions.VerifyStoppedAccount(source,directory,false),"The controlled restart receipt covers a legacy local lifetime with an incomplete startup and obsolete runtime.");
            Assert(File.ReadAllText(Path.Combine(profiles.Root,"ownership.json"))==recorded,
                "Historical process closure does not erase the old model marker or change ownership metadata.");
            var native=new JavaScriptSerializer().Deserialize<NativeSessionState>(File.ReadAllText(nativePath));
            Assert(native.Schema==1 && native.Scopes.All(s=>!s.KernelDrained) && native.Scopes.Single(s=>s.Scope.Generation==legacy.Generation).Scope.ObservationLost,
                "Restart receipts do not fabricate original job-drain proof or rewrite old native source data.");
            var fresh=Launch(sessions,source,sourceDirectory);var freshRecord=fresh.Fence.Export();
            sourceRoot=Process.GetProcessById(freshRecord.RootPid);var pinnedSource=sourceRoot.Handle;
            Assert(fresh.VerifyHistoricalKernelIdle(),"The exact earlier restart receipt satisfies historical coverage for a newly guarded account.");
            Assert(!sessions.VerifyStoppedAccount(source,directory,false),"The old restart receipt cannot certify a new account process as stopped.");
            var destination=Launch(sessions,target,targetDirectory);var targetRecord=destination.Fence.Export();
            targetRoot=Process.GetProcessById(targetRecord.RootPid);var pinnedTarget=targetRoot.Handle;
            var runtime=new NativeOwnershipRuntime(p=>sessions.GetBinding(p),(p,b)=>new NoCompletionReader(),(p,cwd,refresh)=>sessions.VerifyStoppedAccount(p,cwd,refresh));
            var completion=runtime.CompletionSource(source);var command=ownership.Read().NativeCommands.Single();
            Assert(completion.NativeCommandQuiescent(command),"A current source can verify an exact older command's lifetime using its saved restart receipt.");
            var changed=command.Copy();changed.ProfileBirth++;
            Assert(!completion.NativeCommandQuiescent(changed),"A historical command with a changed process creation identity cannot reuse restart evidence.");
            var revision=ownership.Read().Revision;
            Assert(!ownership.ReconcileCompletedActivity(revision,source.Id,new ActivitySet(),completion.StillCurrent,completion.NativeCommandQuiescent) &&
                !ownership.Read().NativeCommands.Single().Completed,"Historical lifetime proof without exact terminal command metadata never clears the command.");
            var terminal=new ActivitySet();terminal.Commands.Add(command.ToolKey);
            Assert(ownership.ReconcileCompletedActivity(revision,source.Id,terminal,completion.StillCurrent,completion.NativeCommandQuiescent) &&
                ownership.Read().NativeCommands.Single().Completed && ownership.Read().Leases.Single().Turns.Contains("old-session|old-turn"),
                "Exact controlled terminal command metadata and its ended lifetime reconcile only that command, preserving the model barrier.");
            using(var broker=new CommandBroker(profiles,runtime.RequireReady,runtime.VerifyIdle,runtime.CompletionSource,runtime))
            {
                CommandBrokerClient.Handoff(profiles.Root,"handoff-request",source.Id,directory,target.Id);
                File.WriteAllText(Path.Combine(sourceDirectory,"release"),"");Assert(sourceRoot.WaitForExit(8000),"The new account fixture exits normally.");
                Assert(sessions.VerifyStoppedAccount(source,directory,false),"Restart receipt and the current exact-group drain cover their separate generations.");
                Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id),
                    "Even a restart receipt and an empty current group cannot erase unresolved model activity.");
                ownership.EndTurn(source.Id,"old-session","old-turn",false); // Controlled logical completion, not a boot inference.
                CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",source.Id,directory,target.Id);
                Assert(ownership.Read().Leases.Single().Owner==target.Id,"Explicit broker handoff composes both lifetime proofs with independent logical completion.");
            }
        }
        finally
        {
            foreach(var path in new[]{sourceDirectory,targetDirectory}) {Directory.CreateDirectory(path);File.WriteAllText(Path.Combine(path,"release"),"");}
            foreach(var process in new[]{sourceRoot,targetRoot}) if(process!=null) {process.WaitForExit(8000);process.Dispose();}
            sessions.Dispose();
        }
    }
}
