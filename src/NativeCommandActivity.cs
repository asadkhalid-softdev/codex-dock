using System;
using System.IO;

namespace CodexDock
{
    // Activity metadata only: no payload, execution reservation, per-command
    // native handle, approval decision, or command replacement is stored.
    public sealed class NativeCommandActivity
    {
        public string Account {get;set;}
        public string Root {get;set;}
        public string ToolKey {get;set;}
        public string ScopeGeneration {get;set;}
        public string RuntimeStamp {get;set;}
        public int ProfilePid {get;set;}
        public long ProfileBirth {get;set;}
        public bool Completed {get;set;}
        internal NativeCommandActivity Copy()
        {return new NativeCommandActivity {Account=Account,Root=Root,ToolKey=ToolKey,ScopeGeneration=ScopeGeneration,RuntimeStamp=RuntimeStamp,ProfilePid=ProfilePid,ProfileBirth=ProfileBirth,Completed=Completed};}
        internal static bool Valid(NativeCommandActivity value)
        {
            Guid generation;
            if(value==null || String.IsNullOrEmpty(value.Account) || String.IsNullOrEmpty(value.Root) || !Path.IsPathRooted(value.Root) || !value.Root.EndsWith("\\") ||
                value.ToolKey==null || !Guid.TryParseExact(value.ScopeGeneration,"N",out generation) || String.IsNullOrEmpty(value.RuntimeStamp) || value.RuntimeStamp.Length>512 ||
                value.ProfilePid<=0 || value.ProfileBirth<=0) return false;
            var parts=value.ToolKey.Split('|');return parts.Length==3 && !Array.Exists(parts,String.IsNullOrEmpty) && !parts[2].StartsWith("approval:",StringComparison.Ordinal);
        }
    }
    internal interface INativeCommandTracking
    {
        // Called synchronously before the PreToolUse success response. The
        // implementation must verify the sender/profile and guarded startup.
        NativeFenceRecord BeforeTool(Profile profile,System.Collections.Generic.Dictionary<string,object> input,int peerPid);
        void VerifyHookSource(Profile profile,System.Collections.Generic.Dictionary<string,object> input,int peerPid);
        void VerifyHandoff(Profile source,Profile target,string root);
        void RequireHandoffSource(Profile profile);
        HarnessAdmissionSource AdmissionSource(Profile profile,int peerPid,string cwd,bool refreshTrust);
    }
    internal interface INativeActivityInspection
    {
        // A display snapshot only. Handoff still requires fresh transactional
        // kernel, harness, historical-lifetime and ownership checks.
        NativeKernelActivity InspectActivity(Profile profile);
    }
}
