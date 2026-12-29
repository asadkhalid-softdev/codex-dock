using System;
using System.Collections.Generic;
using System.IO;
using CodexDock;

internal static class DesktopRestoreTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    internal static int Run(string root)
    {
        checks=0;
        var profile=new Profile {Id="restore",Name="Restore",Root=Path.Combine(root,"restore-profile"),WebDirectory=Path.Combine(root,"restore-profile","web")};
        Directory.CreateDirectory(profile.WebDirectory);
        var instance=new DesktopInstance {Pid=123,Birth=456,Exe=@"C:\previous-runtime\app\ChatGPT.exe",WebDirectory=profile.WebDirectory,Windows=new List<DockWindow>()};
        var current=new DesktopInstance {Pid=124,IsDefault=true,Exe=@"C:\updated-runtime\app\ChatGPT.exe"};
        var instances=new List<DesktopInstance>{current,instance};var discovery=0;var launch=0;var restore=0;
        Func<List<DesktopInstance>,string> changed=all=>{discovery++;throw new IOException("Installed package changed.");};
        Action<Profile,string,List<DesktopInstance>> start=(p,exe,all)=>{launch++;};
        Action<Profile,DesktopInstance> show=(p,found)=>{Assert(p==profile && Object.ReferenceEquals(found,instance),"Restore selects the exact existing profile/process snapshot.");restore++;};
        Assert(DesktopRuntime.OpenSelected(profile,instances,changed,start,show),"An existing account selects restore, even when registered packages changed.");
        Assert(discovery==0 && launch==0 && restore==1,"Restoring an existing account neither discovers the new package nor starts another account.");
        var duplicate=new List<DesktopInstance>{instance,instance};
        Throws(()=>DesktopRuntime.OpenSelected(profile,duplicate,changed,start,show),"Ambiguous existing instances are rejected before restore or launch.");
        Assert(discovery==0 && restore==1 && launch==0,"Ambiguity cannot fall back to package discovery or a replacement.");
        Throws(()=>DesktopRuntime.OpenSelected(profile,new List<DesktopInstance>{current},changed,start,show),"A stopped account still requires validation of the registered runtime.");
        Assert(discovery==1 && launch==0,"An unvalidated new package is never launched.");
        Throws(()=>DesktopRuntime.OpenSelected(profile,instances,changed,start,(p,i)=>{throw new IOException("Source identity changed.");}),"Failed existing-source validation is surfaced.");
        Assert(discovery==1 && launch==0,"A failed restore never retries through a new launch.");
        var other=new DesktopInstance {Pid=125,WebDirectory=Path.Combine(root,"other-account")};
        Throws(()=>DesktopRuntime.OpenSelected(profile,new List<DesktopInstance>{current,other},all=>{discovery++;return "unused";},start,show),"The two-account cap still blocks a third account before launching.");
        Assert(discovery==1 && launch==0,"Capacity refusal performs no package lookup or execution.");
        var restored=DesktopRuntime.OpenSelected(profile,new List<DesktopInstance>(),all=>{discovery++;return "qualified-current-runtime";},(p,exe,all)=>{Assert(exe=="qualified-current-runtime","A cold launch uses the currently qualified package.");launch++;},show);
        Assert(!restored && discovery==2 && launch==1,"A missing account takes the normal cold/guarded launch route.");
        var defaultProfile = new Profile { Id = "default", Name = "Default", IsDefault = true };
        var uri="codex://threads/"+Guid.NewGuid().ToString("D");
        var hop=DesktopRuntime.ReplacementActivation(profile,instance,instances,current.Exe,uri);
        Assert(hop.FileName==current.Exe && hop.Arguments.Contains(DesktopRuntime.Quote(profile.WebDirectory)) &&
            hop.Arguments.EndsWith(DesktopRuntime.Quote(uri)) && hop.EnvironmentVariables["CODEX_HOME"]==Path.Combine(profile.Root,"codex"),
            "The new executable forwards to the original isolated account and thread.");
        Assert(hop.EnvironmentVariables["CODEX_CLI_PATH"]==Path.Combine(Path.GetDirectoryName(current.Exe),"resources","codex.exe"),
            "The recovery hop uses the new verified package's CLI.");
        Throws(()=>DesktopRuntime.ReplacementActivation(profile,instance,duplicate,current.Exe,null),"Ambiguous recovery target");
        Throws(()=>DesktopRuntime.ReplacementActivation(defaultProfile,current,instances,instance.Exe,null),"Default profile cannot use isolated recovery");
        Throws(()=>DesktopRuntime.ReplacementActivation(profile,instance,instances,instance.Exe,null),"Do not retry the same broken executable");
        var reused = new DesktopInstance {Pid=instance.Pid,Birth=instance.Birth+1,Exe=instance.Exe,WebDirectory=profile.WebDirectory};
        Throws(()=>DesktopRuntime.ReplacementActivation(profile,instance,new List<DesktopInstance>{reused},current.Exe,null),"Reused PID cannot receive recovery");
        Throws(()=>DesktopRuntime.ReplacementActivation(profile,instance,new List<DesktopInstance>{other},current.Exe,null),"Never recover through a different account");
        var nativeOpens = 0;
        Action openDefault = () => nativeOpens++;
        var onlyIsolated = new List<DesktopInstance> { instance };
        Assert(!DesktopRuntime.OpenSelected(defaultProfile, onlyIsolated, changed, start, show, openDefault)
            && nativeOpens == 1 && discovery == 2 && launch == 1,
            "A stopped default profile activates its registered app even when custom runtime validation would fail.");
        Assert(DesktopRuntime.OpenSelected(defaultProfile, instances, changed, start,
            (p, existing) => Assert(existing == current, "Default restore selects the existing default process."), openDefault)
            && nativeOpens == 1, "An existing default profile is considered for restore before any fresh activation.");
        Throws(() => DesktopRuntime.OpenSelected(profile, new List<DesktopInstance>(), changed, start, show, openDefault),
            "An isolated profile cannot fall back to Windows default activation.");
        Assert(nativeOpens == 1 && discovery == 3 && launch == 1, "Isolated launch keeps its runtime validation.");
        Throws(() => DesktopRuntime.OpenSelected(defaultProfile, new List<DesktopInstance> { instance, other }, changed, start, show, openDefault),
            "Windows activation still respects the two-account limit.");
        Assert(nativeOpens == 1, "A capacity refusal never activates the default app.");
        var cli=Environment.GetEnvironmentVariable("CODEX_CLI_PATH");var nativeCli=Environment.GetEnvironmentVariable("CODEX_APP_RUNTIME_CLI_PATH");
        var relay=Environment.GetEnvironmentVariable("CODEX_DOCK_DESKTOP_RELAY_REFERENCE");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_CLI_PATH","newer-cli");Environment.SetEnvironmentVariable("CODEX_APP_RUNTIME_CLI_PATH","newer-native-cli");
            Environment.SetEnvironmentVariable("CODEX_DOCK_DESKTOP_RELAY_REFERENCE","newer-relay");
            var activation=DesktopRuntime.ActivationSettings(profile,instance.Exe);
            Assert(activation.FileName==instance.Exe && activation.Arguments.Contains(DesktopRuntime.Quote(profile.WebDirectory)),"An activation hop retains its own executable and isolated frontend path.");
            Assert(activation.EnvironmentVariables["CODEX_HOME"]==Path.Combine(profile.Root,"codex") && activation.EnvironmentVariables["CODEX_SQLITE_HOME"]==Path.Combine(profile.Root,"codex","sqlite"),"Activation retains the target account's backend paths.");
            Assert(!activation.EnvironmentVariables.ContainsKey("CODEX_CLI_PATH") && !activation.EnvironmentVariables.ContainsKey("CODEX_APP_RUNTIME_CLI_PATH") && !activation.EnvironmentVariables.ContainsKey("CODEX_DOCK_DESKTOP_RELAY_REFERENCE"),"A verified activation hop does not inherit a newer account's CLI/relay overrides.");
            Assert(Environment.GetEnvironmentVariable("CODEX_CLI_PATH")=="newer-cli" && Environment.GetEnvironmentVariable("CODEX_APP_RUNTIME_CLI_PATH")=="newer-native-cli","Activation settings never mutate the caller's environment.");
            var pinned=DesktopRuntime.ActivationSettings(profile,instance.Exe,@"C:\known-cache\codex.exe");
            Assert(pinned.EnvironmentVariables["CODEX_CLI_PATH"]==@"C:\known-cache\codex.exe" && pinned.EnvironmentVariables["CODEX_APP_RUNTIME_CLI_PATH"]==@"C:\known-cache\codex.exe","A verified activation supplies both explicit byte-validated core overrides.");
        }
        finally {Environment.SetEnvironmentVariable("CODEX_CLI_PATH",cli);Environment.SetEnvironmentVariable("CODEX_APP_RUNTIME_CLI_PATH",nativeCli);Environment.SetEnvironmentVariable("CODEX_DOCK_DESKTOP_RELAY_REFERENCE",relay);}
        var profiles=ProviderStateTests.Profiles(Path.Combine(root,"blocked-managed-restore"));
        var owner=new OwnershipCoordinator(profiles.Root);var project=Path.Combine(root,"blocked-managed-project");Directory.CreateDirectory(project);
        owner.BeginTurn("alpha",project,"fixture","active");
        using(var blocked=CheckoutProtection.StartConfigured(profiles,()=>{throw new IOException("Unvalidated installed runtime.");}))
        {
            Assert(blocked.StartupError.Contains("Unvalidated installed runtime"),"A guard startup failure is exposed without preventing the launcher from opening.");
            var status=blocked.Read();
            Assert(status.ReadinessErrors.Count==2 && status.State.Leases.Count==1 && status.State.Leases[0].Turns.Count==1,"Unavailable managed startup preserves the owner and active barrier while reporting both accounts unavailable for work.");
            Throws(()=>blocked.Request("alpha",project,"beta"),"Blocked managed startup cannot admit a handoff through a preview fallback.");
            Assert(owner.Read().Leases[0].Owner=="alpha" && owner.Read().Leases[0].PendingTarget==null,"Failed handoff preserves exact ownership.");
        }
        return checks;
    }
}
