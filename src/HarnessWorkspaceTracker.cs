using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CodexDock
{
    internal sealed class HarnessWorkspaceChoice
    {
        public string ThreadId {get;set;}
        public string WorkingDirectory {get;set;}
        public long Revision {get;set;}
    }
    internal sealed class HarnessWorkspaceState
    {
        public string WorkingDirectory {get;set;}
        public bool Known {get;set;}
        public bool Pending {get;set;}
        public bool Changed {get;set;}
    }

    // Effective settings, not the cwd saved in a thread's initial history.
    // No prompts/configuration/history bodies are retained here.
    internal sealed class HarnessWorkspaceTracker
    {
        private readonly object gate=new object();
        private readonly Dictionary<string,Entry> threads=new Dictionary<string,Entry>();
        private readonly Dictionary<string,Request> requests=new Dictionary<string,Request>();
        private long settingsSequence;
        private sealed class Entry
        {
            public string Cwd;
            public long Revision,LastSettings;
            public int Pending;
            public bool Known,Changed,Uncertain,Raced;
        }
        private sealed class Request
        {
            public string Method,Thread,Cwd;
            public long SettingsSequence;
            public bool Overlap;
        }
        private static string Text(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as string : null;}
        private static Dictionary<string,object> Object(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as Dictionary<string,object> : null;}
        private static string Key(object id)
        {
            if(id is string && HarnessTurnAdmission.Identity((string)id)) return "s:"+(string)id;
            if(id is int || id is long) return "n:"+Convert.ToString(id,CultureInfo.InvariantCulture);
            throw new FormatException("Invalid workspace request identity.");
        }
        internal static bool Absolute(string cwd)
        {
            if(String.IsNullOrEmpty(cwd) || cwd.Length>4096 || cwd.Any(Char.IsControl)) return false;
            try
            {
                var root=Path.GetPathRoot(cwd);
                return Path.IsPathRooted(cwd) && root.Length>=3 &&
                    ((root.Length==3 && Char.IsLetter(root[0]) && root[1]==':' && (root[2]=='\\' || root[2]=='/')) ||
                     (root.StartsWith("\\\\",StringComparison.Ordinal) && !root.StartsWith("\\\\?",StringComparison.Ordinal) &&
                      !root.StartsWith("\\\\.",StringComparison.Ordinal) && root.Trim('\\').Split('\\').Length==2));
            }
            catch(ArgumentException) {return false;}
        }
        private Entry Thread(string id)
        {
            if(!HarnessTurnAdmission.Identity(id)) throw new FormatException("Invalid workspace chat identity.");
            Entry entry;
            if(!threads.TryGetValue(id,out entry))
            {if(threads.Count>=512) throw new IOException("Workspace observation capacity is exhausted.");entry=new Entry();threads.Add(id,entry);}
            return entry;
        }
        private static void Set(Entry entry,string cwd)
        {
            if(!Absolute(cwd)) throw new FormatException("The effective workspace is not an absolute directory.");
            entry.Cwd=cwd;entry.Known=true;entry.Uncertain=false;entry.Changed=true;entry.Revision++;
        }
        private static void RequireStable(Entry entry)
        {
            if(entry.Pending!=0 || entry.Uncertain) throw new IOException("The chat's workspace change is pending or unverified. Wait for confirmed native settings before starting more work.");
        }
        // fallback must itself be a qualified current-settings source. It is
        // never used to repair an observed uncertain/pending change. The normal
        // binder can omit it and require native settings observed on this stream.
        internal HarnessWorkspaceChoice Capture(string thread,string explicitCwd,Func<string,string> fallback)
        {
            long revision;
            lock(gate)
            {
                var entry=Thread(thread);RequireStable(entry);revision=entry.Revision;
                if(explicitCwd!=null || entry.Known)
                {
                    var cwd=explicitCwd ?? entry.Cwd;
                    if(!Absolute(cwd)) throw new IOException("The chat's workspace must be an absolute directory.");
                    return new HarnessWorkspaceChoice {ThreadId=thread,WorkingDirectory=cwd,Revision=revision};
                }
            }
            var resolved=fallback==null ? null : fallback(thread); // No observer lock across external I/O.
            lock(gate)
            {
                var entry=Thread(thread);RequireStable(entry);
                if(entry.Revision!=revision) throw new IOException("The chat's workspace changed while current settings were being read.");
                if(!Absolute(resolved)) throw new IOException("The chat's current workspace could not be established.");
                entry.Cwd=resolved;entry.Known=true;entry.Revision++;
                return new HarnessWorkspaceChoice {ThreadId=thread,WorkingDirectory=resolved,Revision=entry.Revision};
            }
        }
        internal bool Current(HarnessWorkspaceChoice choice)
        {
            lock(gate)
            {
                Entry entry;
                return choice!=null && threads.TryGetValue(choice.ThreadId,out entry) && entry.Pending==0 && !entry.Uncertain && entry.Revision==choice.Revision;
            }
        }
        internal HarnessWorkspaceState Read(string thread)
        {
            lock(gate)
            {
                Entry entry;if(!threads.TryGetValue(thread,out entry)) return new HarnessWorkspaceState();
                return new HarnessWorkspaceState {WorkingDirectory=entry.Cwd,Known=entry.Known && !entry.Uncertain && entry.Pending==0,
                    Pending=entry.Pending!=0,Changed=entry.Changed};
            }
        }
        internal void CheckSettingsChange(Dictionary<string,object> message)
        {
            object id;if(!message.TryGetValue("id",out id)) throw new IOException("A settings change requires a native request identity.");Key(id);
            var parameters=Object(message,"params");object cwd;
            if(parameters==null || !HarnessTurnAdmission.Identity(Text(parameters,"threadId"))) throw new IOException("The settings request has no verified chat identity.");
            if(!parameters.TryGetValue("cwd",out cwd) || cwd==null) return;
            if(!(cwd is string) || !Absolute((string)cwd)) throw new IOException("The workspace override must be an absolute directory.");
            lock(gate) {var entry=Thread(Text(parameters,"threadId"));if(entry.Pending!=0) throw new IOException("A workspace change is already pending for this chat.");}
        }
        internal void Observe(bool frontend,Dictionary<string,object> message)
        {
            lock(gate)
            {
                var method=Text(message,"method");var parameters=Object(message,"params");object id;
                if(frontend)
                {
                    if(!message.TryGetValue("id",out id)) return;
                    var establishes=method=="thread/start" || method=="thread/resume" || method=="thread/fork";
                    var cwd=Text(parameters,"cwd");
                    if(!establishes && !((method=="turn/start" || method=="thread/settings/update") && cwd!=null)) return;
                    if(requests.Count>=2048) throw new IOException("Workspace request observation capacity is exhausted.");
                    var request=new Request {Method=method,Thread=method=="thread/resume" || !establishes ? Text(parameters,"threadId") : null,Cwd=cwd,SettingsSequence=settingsSequence};
                    if(request.Thread!=null)
                    {
                        var entry=Thread(request.Thread);request.Overlap=entry.Pending!=0;
                        entry.Pending++;entry.Changed=true;entry.Revision++;
                        if(request.Overlap) {entry.Uncertain=true;entry.Raced=true;}
                    }
                    requests.Add(Key(id),request);return;
                }
                if(method=="thread/settings/updated")
                {
                    var entry=Thread(Text(parameters,"threadId"));
                    var settings=Object(parameters,"threadSettings");Set(entry,Text(settings,"cwd"));
                    entry.LastSettings=++settingsSequence;
                    // A fresh settings event does not remove unresolved RPCs.
                    if(entry.Pending==0) entry.Raced=false;
                    else if(entry.Raced) entry.Uncertain=true;
                    return;
                }
                if(method!=null || !message.TryGetValue("id",out id)) return;
                Request pending;if(!requests.TryGetValue(Key(id),out pending)) return;requests.Remove(Key(id));
                var original=pending.Thread==null ? null : Thread(pending.Thread);
                if(original!=null) {original.Pending--;original.Revision++;}
                object error;var result=Object(message,"result");
                if((message.TryGetValue("error",out error) && error!=null) || result==null)
                {if(original!=null) {original.Uncertain=true;original.Known=false;}return;}
                if(pending.Method=="thread/start" || pending.Method=="thread/resume" || pending.Method=="thread/fork")
                {
                    var actual=Text(Object(result,"thread"),"id");var entry=Thread(actual);
                    if(original!=null && actual!=pending.Thread) {original.Uncertain=true;original.Known=false;}
                    var cwd=Text(result,"cwd");if(!Absolute(cwd)) throw new FormatException("The native resume/start response has no absolute effective workspace.");
                    if(entry.LastSettings<=pending.SettingsSequence) Set(entry,cwd);
                    if(pending.Overlap || entry.Raced || entry.Pending!=0 || (original!=null && original.Raced)) {entry.Uncertain=true;entry.Known=false;}
                }
                else if(original!=null)
                {
                    // One pending request is admitted per chat. If settings
                    // arrived after its forwarding checkpoint, their effective
                    // path wins over the requested spelling/path alias.
                    if(original.LastSettings<=pending.SettingsSequence) Set(original,pending.Cwd);
                    if(pending.Overlap || original.Raced || original.Pending!=0) {original.Uncertain=true;original.Known=false;}
                }
            }
        }
    }
}
