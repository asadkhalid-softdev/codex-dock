using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class HookGuardChanged : IOException
    {public HookGuardChanged(string message) : base(message) {}}
    internal sealed class ManagedHookPlan
    {
        public int Schema {get;set;}
        public string ProfileId {get;set;}
        public string HookFile {get;set;}
        public string HookExecutable {get;set;}
        public string ExecutableHash {get;set;}
        public string Command {get;set;}
        public string BeforeHash {get;set;}
        public string CandidateHash {get;set;}
        public string CandidatePath {get;set;}
        public bool Installed {get;set;}
    }
    internal static class ManagedHookRegistration
    {
        internal static readonly string[] Events={"PreToolUse","PermissionRequest","PostToolUse","SessionStart","SessionEnd","UserPromptSubmit","SubagentStart","SubagentStop","Stop","Interrupt"};
        internal const string Label="Codex Dock checkout protection";
        internal static string Digest(string text)
        {using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();}
        internal static int Timeout(string name) {return name=="Interrupt" || name=="SessionEnd" ? 3 : 10;}
        internal static Dictionary<string,object> Handler(string command,string name)
        {return new Dictionary<string,object>{{"type","command"},{"command",command},{"timeout",Timeout(name)},{"statusMessage",Label}};}
        private static bool SameHandler(Dictionary<string,object> handler,string command,string name)
        {
            object timeout;
            return handler.Count==4 && HookDispatcher.Field(handler,"type")=="command" && HookDispatcher.Field(handler,"command")==command &&
                HookDispatcher.Field(handler,"statusMessage")==Label && handler.TryGetValue("timeout",out timeout) &&
                (timeout is int || timeout is long) && Convert.ToInt64(timeout)==Timeout(name);
        }
        internal static string Transform(string existing,string command,bool remove=false)
        {
            var json=new JavaScriptSerializer {MaxJsonLength=4*1024*1024};
            var document=json.Deserialize<Dictionary<string,object>>(existing);object raw;
            if(document==null) throw new IOException("Hook configuration must be an object.");
            var hooks=document.TryGetValue("hooks",out raw) ? raw as Dictionary<string,object> : new Dictionary<string,object>();
            if(hooks==null) throw new IOException("Unsupported hook configuration.");document["hooks"]=hooks;
            foreach(var name in Events)
            {
                var groups=hooks.TryGetValue(name,out raw) ? raw as IList : new object[0];
                if(groups==null) throw new IOException("Unsupported hook event configuration.");
                var changed=new List<object>();var found=0;
                foreach(var value in groups)
                {
                    var group=value as Dictionary<string,object>;
                    var handlers=group!=null && group.TryGetValue("hooks",out raw) ? raw as IList : null;
                    if(handlers==null) throw new IOException("Unsupported hook matcher group.");
                    var kept=new List<object>();
                    foreach(var item in handlers)
                    {
                        var handler=item as Dictionary<string,object>;
                        if(handler!=null && HookDispatcher.Field(handler,"command")==command)
                        {
                            if(group.Keys.Any(k=>k!="hooks") || !SameHandler(handler,command,name))
                                throw new IOException("An existing Dock definition differs from the prepared registration.");
                            found++;if(remove) continue;
                        }
                        kept.Add(item);
                    }
                    var clone=new Dictionary<string,object>(group);clone["hooks"]=kept;
                    if(kept.Count>0 || group.Keys.Any(k=>k!="hooks") || !remove) changed.Add(clone);
                }
                if(found>1) throw new IOException("Duplicate Dock hook definitions require review before setup.");
                if(!remove && found==0) changed.Add(new Dictionary<string,object>{{"hooks",new[]{Handler(command,name)}}});
                if(hooks.ContainsKey(name) || changed.Count>0) hooks[name]=changed;
            }
            return json.Serialize(document);
        }
        public static string PlanPath(ProfileStore store,string profileId)
        {return Path.Combine(store.Root,"managed-hooks",profileId,"registration.json");}
        public static ManagedHookPlan Prepare(ProfileStore store,Profile profile,string executable)
        {
            if(!store.Read().Any(p=>p.Id==profile.Id)) throw new IOException("The account is no longer registered.");
            var hash=RuntimeCompatibility.Hash(executable);
            var component=Path.Combine(store.Root,"components",hash,"DockHook.exe");Directory.CreateDirectory(Path.GetDirectoryName(component));
            if(!File.Exists(component)) File.Copy(executable,component,false);
            if(RuntimeCompatibility.Hash(component)!=hash) throw new IOException("The immutable hook component has changed.");
            var hookFile=Path.Combine(AccountIdentity.Home(profile),"hooks.json");
            var before=File.Exists(hookFile) ? File.ReadAllText(hookFile) : "{}";
            var command=HookCommandLine.PowerShell(component,store.Root,profile.Id,"--broker");
            var path=PlanPath(store,profile.Id);
            if(File.Exists(path))
            {
                var previous=Load(store,profile);
                if(previous.Installed)
                {
                    if(previous.Command==command && previous.CandidateHash==Digest(before)) return previous;
                    throw new IOException("Remove the previous managed hook registration deliberately before preparing a replacement. Its component was preserved.");
                }
            }
            var candidate=Transform(before,command);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var plan=new ManagedHookPlan {Schema=1,ProfileId=profile.Id,HookFile=hookFile,HookExecutable=component,ExecutableHash=hash,Command=command,
                BeforeHash=Digest(before),CandidateHash=Digest(candidate),CandidatePath=Path.Combine(Path.GetDirectoryName(path),"hooks-candidate.json")};
            WriteNew(plan.CandidatePath,candidate);WriteNew(path,new JavaScriptSerializer().Serialize(plan));return plan;
        }
        private static void WriteNew(string path,string content,bool keepBackup=false)
        {
            var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false))) {writer.Write(content);writer.Flush();stream.Flush(true);}
                if(File.Exists(path)) File.Replace(temporary,path,path+(keepBackup ? ".dock-managed-"+Guid.NewGuid().ToString("N")+".bak" : ".bak"));else File.Move(temporary,path);
            }
            finally {if(File.Exists(temporary)) File.Delete(temporary);}
        }
        public static ManagedHookPlan Load(ProfileStore store,Profile profile)
        {
            var plan=new JavaScriptSerializer().Deserialize<ManagedHookPlan>(File.ReadAllText(PlanPath(store,profile.Id)));
            if(plan==null || plan.Schema!=1 || plan.ProfileId!=profile.Id || plan.HookFile!=Path.Combine(AccountIdentity.Home(profile),"hooks.json") ||
                plan.HookExecutable!=Path.Combine(store.Root,"components",plan.ExecutableHash??"","DockHook.exe") ||
                plan.Command!=HookCommandLine.PowerShell(plan.HookExecutable,store.Root,profile.Id,"--broker") ||
                plan.CandidatePath!=Path.Combine(Path.GetDirectoryName(PlanPath(store,profile.Id)),"hooks-candidate.json") ||
                String.IsNullOrEmpty(plan.ExecutableHash) || plan.ExecutableHash.Length!=64 || plan.ExecutableHash.Any(c=>!Uri.IsHexDigit(c)) ||
                String.IsNullOrEmpty(plan.BeforeHash) || String.IsNullOrEmpty(plan.CandidateHash)) throw new IOException("The managed hook registration is invalid.");
            return plan;
        }
        public static void Install(ProfileStore store,Profile profile)
        {
            var plan=Load(store,profile);
            if(RuntimeCompatibility.Hash(plan.HookExecutable)!=plan.ExecutableHash) throw new IOException("The prepared hook component changed.");
            var candidate=File.ReadAllText(plan.CandidatePath);
            if(Digest(candidate)!=plan.CandidateHash) throw new IOException("The reviewable hook candidate changed. Prepare it again.");
            var before=File.Exists(plan.HookFile) ? File.ReadAllText(plan.HookFile) : "{}";
            if(Digest(before)!=plan.BeforeHash && Digest(before)!=plan.CandidateHash) throw new IOException("The account's hooks changed after preparation. Nothing was installed.");
            Directory.CreateDirectory(Path.GetDirectoryName(plan.HookFile));
            if(Digest(before)!=plan.CandidateHash) WriteNew(plan.HookFile,candidate,true);
            plan.Installed=true;WriteNew(PlanPath(store,profile.Id),new JavaScriptSerializer().Serialize(plan));
            // Once setup has begun, missing registrations must not silently
            // downgrade the companion to its unprotected preview mode.
            WriteNew(Path.Combine(store.Root,"managed-mode.json"),"{\"Schema\":1}");
        }
        public static void Remove(ProfileStore store,Profile profile)
        {
            var plan=Load(store,profile);
            var before=File.ReadAllText(plan.HookFile);
            var after=Transform(before,plan.Command,true);
            if(before!=after) WriteNew(plan.HookFile,after,true);
            plan.Installed=false;WriteNew(PlanPath(store,profile.Id),new JavaScriptSerializer().Serialize(plan));
            // Deliberate last-registration removal can leave managed mode.
            // Account data and every ownership/startup record stay untouched.
            if(!store.Read().Any(p=>File.Exists(PlanPath(store,p.Id)) && Load(store,p).Installed))
                File.Delete(Path.Combine(store.Root,"managed-mode.json"));
        }
        internal static string ValidateTrust(ManagedHookPlan plan,string cwd,HookTrustSnapshot snapshot)
        {
            object raw;
            var entries=snapshot!=null && snapshot.Hooks!=null && snapshot.Hooks.TryGetValue("data",out raw) ? raw as IList : null;
            if(snapshot==null || !snapshot.FeatureEnabled || entries==null || entries.Count!=1) throw new HookGuardChanged("Required hooks are disabled or their effective configuration is unknown.");
            var entry=entries[0] as Dictionary<string,object>;
            if(entry==null || HookDispatcher.Field(entry,"cwd")==null || !DesktopRuntime.SamePath(HookDispatcher.Field(entry,"cwd"),cwd)) throw new IOException("The hook-readiness workspace changed.");
            foreach(var name in new[]{"errors","warnings"})
                if(!entry.TryGetValue(name,out raw) || !(raw is IList) || ((IList)raw).Count!=0) throw new IOException("Hook configuration reports errors or warnings. Resolve them before enabling protection.");
            if(!entry.TryGetValue("hooks",out raw) || !(raw is IList)) throw new IOException("Unsupported loaded hook metadata.");
            var loaded=((IList)raw).Cast<object>().Select(h=>h as Dictionary<string,object>).ToList();var hashes=new List<string>();
            if(loaded.Count(h=>h!=null && HookDispatcher.Field(h,"command")==plan.Command)!=Events.Length)
                throw new HookGuardChanged("The exact ten managed hook definitions are missing, duplicated or extended. Review setup before starting more managed work.");
            foreach(var name in Events)
            {
                var key=Char.ToLowerInvariant(name[0])+name.Substring(1);
                var matches=loaded.Where(h=>h!=null && HookDispatcher.Field(h,"command")==plan.Command && HookDispatcher.Field(h,"eventName")==key).ToList();
                var hook=matches.Count==1 ? matches[0] : null;
                if(hook==null || HookDispatcher.Field(hook,"handlerType")!="command" || HookDispatcher.Field(hook,"source")!="user" ||
                    HookDispatcher.Field(hook,"sourcePath")==null || !DesktopRuntime.SamePath(HookDispatcher.Field(hook,"sourcePath"),plan.HookFile) ||
                    !hook.TryGetValue("enabled",out raw) || !(raw is bool) || !(bool)raw || HookDispatcher.Field(hook,"trustStatus")!="trusted" ||
                    !hook.TryGetValue("timeoutSec",out raw) || Convert.ToInt64(raw)!=Timeout(name) || HookDispatcher.Field(hook,"statusMessage")!=Label ||
                    (hook.TryGetValue("matcher",out raw) && raw!=null) || (hook.TryGetValue("async",out raw) && (!(raw is bool) || (bool)raw)) ||
                    String.IsNullOrWhiteSpace(HookDispatcher.Field(hook,"currentHash")))
                    throw new HookGuardChanged("Review and trust the exact ten Codex Dock checkout protection definitions in this account's Settings → Hooks.");
                hashes.Add(key+":"+HookDispatcher.Field(hook,"currentHash"));
            }
            return Digest(plan.Command+"|"+plan.CandidateHash+"|"+plan.ExecutableHash+"|"+String.Join("|",hashes));
        }
    }
}
