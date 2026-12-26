using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace CodexDock
{
    internal sealed class ManagedHookGuard
    {
        private readonly object gate=new object();
        private readonly ProfileStore store;
        private readonly Func<Profile,string,HookTrustSnapshot> read;
        private sealed class Proof {public string Key,Stamp;}
        private readonly Dictionary<string,Proof> verified=new Dictionary<string,Proof>();
        public ManagedHookGuard(ProfileStore store) : this(store,Reader()) {}
        internal ManagedHookGuard(ProfileStore store,Func<Profile,string,HookTrustSnapshot> read) {this.store=store;this.read=read;}
        private static Func<Profile,string,HookTrustSnapshot> Reader()
        {
            var exe=DesktopRuntime.FindExecutable(new List<DesktopInstance>());DesktopRuntime.CheckCompatibility(exe);
            var core=Path.Combine(Path.GetDirectoryName(exe),"resources","codex.exe");
            return (profile,cwd)=>new HookTrustReader(core,profile,cwd).Read(cwd,CancellationToken.None);
        }
        internal static bool IsConfigured(ProfileStore store)
        {
            var path=Path.Combine(store.Root,"managed-mode.json");
            if(!File.Exists(path))
            {
                if(store.Read().Exists(p=>File.Exists(ManagedHookRegistration.PlanPath(store,p.Id)) && ManagedHookRegistration.Load(store,p).Installed))
                    throw new IOException("Managed setup metadata is missing. Restore it rather than downgrading an installed registration to preview mode.");
                return false;
            }
            var data=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(path));object schema;
            if(data==null || data.Count!=1 || !data.TryGetValue("Schema",out schema) || !(schema is int) || (int)schema!=1)
                throw new IOException("Managed setup metadata is invalid. Protection was not downgraded to preview mode.");
            return true;
        }
        private ManagedHookPlan Local(Profile profile)
        {
            var plan=ManagedHookRegistration.Load(store,profile);
            if(!plan.Installed || RuntimeCompatibility.Hash(plan.HookExecutable)!=plan.ExecutableHash ||
                ManagedHookRegistration.Digest(File.ReadAllText(plan.HookFile))!=plan.CandidateHash)
                throw new HookGuardChanged("The installed Codex Dock hook definitions or component changed. Review setup before starting more managed work.");
            return plan;
        }
        private static string Key(ManagedHookPlan plan) {return plan.Command+"|"+plan.CandidateHash+"|"+plan.ExecutableHash;}
        public void CheckAdmission(Profile profile,string cwd)
        {
            var plan=Local(profile);var key=Key(plan);
            string stamp;
            try {stamp=ManagedHookRegistration.ValidateTrust(plan,cwd,read(profile,cwd));}
            catch(HookGuardChanged)
            {lock(gate) verified[profile.Id]=new Proof {Key=key};throw;}
            if(Key(Local(profile))!=key) throw new HookGuardChanged("The hook registration changed during verification.");
            lock(gate) verified[profile.Id]=new Proof {Key=key,Stamp=stamp};
        }
        public string RequireStamp(Profile profile)
        {
            var plan=Local(profile);var key=Key(plan);Proof proof;
            lock(gate)
                if(verified.TryGetValue(profile.Id,out proof))
                {
                    if(proof.Key!=key || proof.Stamp==null) throw new HookGuardChanged("The managed hook guard changed. Review setup and reopen the account through Dock.");
                    return proof.Stamp;
                }
            CheckAdmission(profile,store.Root);
            lock(gate) return verified[profile.Id].Stamp;
        }
    }
}
