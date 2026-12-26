using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class ManagedHookTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static HookTrustSnapshot Snapshot(ManagedHookPlan plan,string cwd)
    {
        return new HookTrustSnapshot {FeatureEnabled=true,Hooks=new Dictionary<string,object>{{"data",new object[]{new Dictionary<string,object>{
            {"cwd",cwd},{"errors",new object[0]},{"warnings",new object[0]},
            {"hooks",ManagedHookRegistration.Events.Select(name=>(object)new Dictionary<string,object>{
                {"eventName",Char.ToLowerInvariant(name[0])+name.Substring(1)},{"command",plan.Command},{"source","user"},{"sourcePath",plan.HookFile},
                {"handlerType","command"},{"enabled",true},{"trustStatus","trusted"},{"currentHash","definition-"+name},
                {"timeoutSec",ManagedHookRegistration.Timeout(name)},{"statusMessage",ManagedHookRegistration.Label},{"matcher",null},{"async",false}
            }).ToArray()}
        }}}}};
    }
    private static Dictionary<string,object> Entry(HookTrustSnapshot snapshot) {return (Dictionary<string,object>)((IList)snapshot.Hooks["data"])[0];}
    private static Dictionary<string,object> First(HookTrustSnapshot snapshot) {return (Dictionary<string,object>)((IList)Entry(snapshot)["hooks"])[0];}
    public static int Server(string mode,string directory)
    {
        var json=new JavaScriptSerializer {MaxJsonLength=8*1024*1024};string line;
        while((line=Console.ReadLine())!=null)
        {
            var request=json.Deserialize<Dictionary<string,object>>(line);object id;if(!request.TryGetValue("id",out id)) continue;
            var method=(string)request["method"];
            if(mode=="timeout") {Thread.Sleep(5000);return 0;}
            if(mode=="eof") return 0;
            if(method=="initialize") {Console.WriteLine(json.Serialize(new {id=id,result=new {}}));continue;}
            if(method!="hooks/list" && method!="config/read") return 8;
            if(mode=="error") {Console.WriteLine(json.Serialize(new {id=id,error=new {code=-32000,message="PRIVATE_BACKEND_ERROR"}}));continue;}
            object result=method=="hooks/list" ? json.DeserializeObject(File.ReadAllText(Path.Combine(directory,"metadata.json"))) :
                (object)new {config=new {features=new Dictionary<string,object>{{"hooks",mode!="disabled"}}}};
            if(mode=="large") result=new {padding=new string('x',5*1024*1024)};
            Console.WriteLine(json.Serialize(new {id=mode=="identity" ? 90 : (int)id,result=result}));
        }
        return 0;
    }
    private static HookTrustReader Reader(string mode,string directory,int timeout=3000)
    {
        return new HookTrustReader(()=>new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,
            "--hook-readiness-server "+DesktopRuntime.Quote(mode)+" "+DesktopRuntime.Quote(directory)),timeout);
    }
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"managed-hook-setup");var profiles=new ProfileStore(Path.Combine(directory,"profiles"));var profile=profiles.Add("Alpha");
        var home=AccountIdentity.Home(profile);Directory.CreateDirectory(home);var hooks=Path.Combine(home,"hooks.json");
        var original="{\"extra\":{\"preserve\":true},\"hooks\":{\"PreToolUse\":[{\"matcher\":\"Bash\",\"hooks\":[{\"type\":\"command\",\"command\":\"unrelated-handler\",\"timeout\":6}]}]}}";
        File.WriteAllText(hooks,original);
        var plan=ManagedHookRegistration.Prepare(profiles,profile,System.Reflection.Assembly.GetExecutingAssembly().Location);
        Assert(File.ReadAllText(hooks)==original && !plan.Installed && !ManagedHookGuard.IsConfigured(profiles),"Preparation preserves the live hook file and leaves managed mode inactive");
        Assert(File.Exists(plan.CandidatePath) && RuntimeCompatibility.Hash(plan.HookExecutable)==plan.ExecutableHash,"Preparation freezes the exact helper bytes in a content-addressed component path");
        var candidate=File.ReadAllText(plan.CandidatePath);
        Assert(candidate.Contains("unrelated-handler") && candidate.Contains("preserve") && ManagedHookRegistration.Transform(candidate,plan.Command)==candidate,
            "The candidate preserves unrelated configuration and repeated preparation is idempotent");
        Assert(ManagedHookRegistration.Events.All(name=>candidate.Contains("\""+name+"\"")),"Every required lifecycle and admission event is prepared");
        File.WriteAllText(hooks,original+" ");
        Throws(()=>ManagedHookRegistration.Install(profiles,profile),"Installation rejects a live file changed after preparation");
        Assert(File.ReadAllText(hooks)==original+" ","Rejected installation preserves the changed file");
        File.WriteAllText(hooks,original);ManagedHookRegistration.Install(profiles,profile);
        Assert(ManagedHookGuard.IsConfigured(profiles) && ManagedHookRegistration.Load(profiles,profile).Installed,"Installing the prepared definitions explicitly selects managed mode without granting trust");
        var modePath=Path.Combine(profiles.Root,"managed-mode.json");var modeData=File.ReadAllText(modePath);File.Delete(modePath);
        Throws(()=>ManagedHookGuard.IsConfigured(profiles),"A missing mode marker cannot silently downgrade an installed registration");
        File.WriteAllText(modePath,modeData);
        var backups=Directory.GetFiles(home,"hooks.json.dock-managed-*.bak").Length;
        ManagedHookRegistration.Install(profiles,profile);
        Assert(backups==1 && Directory.GetFiles(home,"hooks.json.dock-managed-*.bak").Length==1,"Idempotent installation preserves the original unique configuration backup");
        Assert(ManagedHookRegistration.Prepare(profiles,profile,System.Reflection.Assembly.GetExecutingAssembly().Location).Installed,"Re-preparing an unchanged installed component preserves its active registration");
        var good=Snapshot(plan,directory);var expected=ManagedHookRegistration.ValidateTrust(plan,directory,good);
        Assert(expected.Length==64,"A complete trusted registration yields a bounded identity stamp");
        foreach(var value in new[]{"untrusted","modified","managed"})
        {var changed=Snapshot(plan,directory);First(changed)["trustStatus"]=value;Throws(()=>ManagedHookRegistration.ValidateTrust(plan,directory,changed),"Only exact user-trusted definitions qualify: "+value);}
        foreach(var change in new Action<HookTrustSnapshot>[] {
            s=>First(s)["enabled"]=false,s=>First(s)["async"]=true,s=>First(s)["matcher"]="Bash",s=>First(s)["command"]="another-command",
            s=>First(s)["source"]="project",s=>First(s)["sourcePath"]=Path.Combine(directory,"foreign-hooks.json"),s=>First(s)["handlerType"]="mcpTool",
            s=>First(s)["timeoutSec"]=1,s=>First(s)["statusMessage"]="another-label",s=>First(s)["currentHash"]="",s=>s.FeatureEnabled=false,
            s=>Entry(s)["errors"]=new[]{new {message="PRIVATE_ERROR"}},s=>Entry(s)["warnings"]=new[]{"PRIVATE_WARNING"},s=>Entry(s)["cwd"]=home,
            s=>Entry(s)["hooks"]=((IList)Entry(s)["hooks"]).Cast<object>().Skip(1).ToArray(),
            s=>Entry(s)["hooks"]=((IList)Entry(s)["hooks"]).Cast<object>().Concat(new[]{(object)First(s)}).ToArray()})
        {var changed=Snapshot(plan,directory);change(changed);Throws(()=>ManagedHookRegistration.ValidateTrust(plan,directory,changed),"Changed, incomplete or filtered effective definitions do not qualify");}
        var current=Snapshot(plan,directory);var reads=0;
        var guard=new ManagedHookGuard(profiles,(p,cwd)=>{reads++;Entry(current)["cwd"]=cwd;return current;});
        Assert(guard.RequireStamp(profile)==expected && reads==1,"Initial readiness verifies native trust once");
        Assert(guard.RequireStamp(profile)==expected && reads==1,"Identity checks reuse verified trust only while the exact installed bytes stay unchanged");
        First(current)["trustStatus"]="untrusted";
        Throws(()=>guard.CheckAdmission(profile,directory),"Admission refresh observes native trust revocation even when the file bytes are unchanged");
        Throws(()=>guard.RequireStamp(profile),"Known trust loss cannot fall back to the last successful proof");
        current=Snapshot(plan,directory);guard.CheckAdmission(profile,directory);
        Assert(guard.RequireStamp(profile)==expected,"Explicit fresh verification can qualify restored definitions for a new guarded startup");
        File.WriteAllText(Path.Combine(directory,"metadata.json"),new JavaScriptSerializer().Serialize(good.Hooks));
        Assert(ManagedHookRegistration.ValidateTrust(plan,directory,Reader("good",directory).Read(directory,CancellationToken.None))==expected,
            "The read-only process transport returns exact hooks and stable enabled-feature metadata");
        Assert(!Reader("disabled",directory).Read(directory,CancellationToken.None).FeatureEnabled,"An explicit global hook-feature override is retained as disabled");
        foreach(var mode in new[]{"identity","error","eof","large"})
            Throws(()=>Reader(mode,directory).Read(directory,CancellationToken.None),"Unverified hook metadata fails closed: "+mode);
        var timer=Stopwatch.StartNew();Throws(()=>Reader("timeout",directory,250).Read(directory,CancellationToken.None),"Hook metadata cannot wait indefinitely");
        Assert(timer.ElapsedMilliseconds<2500,"A timed-out hook check stops only its private metadata process promptly");
        using(var cancel=new CancellationTokenSource()) {cancel.Cancel();Throws(()=>Reader("good",directory).Read(directory,cancel.Token),"Cancelled trust verification supplies no proof");}
        ManagedHookRegistration.Remove(profiles,profile);
        var after=File.ReadAllText(hooks);
        Assert(after.Contains("unrelated-handler") && after.Contains("preserve") && !after.Contains(plan.Command),"Removal deletes only exact owned definitions and preserves unrelated settings");
        Assert(!ManagedHookGuard.IsConfigured(profiles) && !ManagedHookRegistration.Load(profiles,profile).Installed,"Deliberate last-registration removal leaves managed mode without deleting account metadata");
        return checks;
    }
}
