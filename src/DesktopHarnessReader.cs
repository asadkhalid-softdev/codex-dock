using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class DesktopThreadObservation
    {
        public string ProfileId {get;set;}
        public int DesktopPid {get;set;}
        public long DesktopBirth {get;set;}
        public string ThreadId {get;set;}
        public string WorkingDirectory {get;set;}
        public string Status {get;set;}
        public string[] ActiveFlags {get;set;}
        public long ObservedUtcTicks {get;set;}
        // A live UI status is not proof that all command descendants exited.
        public bool DescendantCompletionQualified {get {return false;}}
    }

    // Read-only access to the already-running official Desktop account. Uses
    // that account's selected chat as native app-tools request context. No new
    // backend, chat, turn, command, approval response, or auth operation exists
    // on this interface. The protocol is private and compatibility-pinned.
    internal sealed class DesktopHarnessReader
    {
        private readonly string profileId,channel,contextThread;
        private readonly int pid;
        private readonly long birth;
        private const int Maximum=8*1024*1024;
        internal DesktopHarnessReader(string profileId,int pid,long birth,string channel,string contextThread)
        {
            if(String.IsNullOrEmpty(profileId) || pid<=0 || birth<=0) throw new ArgumentException("Incomplete Desktop account identity.");
            RequireChannel(channel);RequireThread(contextThread);
            this.profileId=profileId;this.pid=pid;this.birth=birth;this.channel=channel;this.contextThread=contextThread;
        }
        internal static void RequireChannel(string channel)
        {
            Guid id;
            const string prefix="codex-app-tools-";
            if(channel==null || !channel.StartsWith(prefix,StringComparison.Ordinal) || !Guid.TryParseExact(channel.Substring(prefix.Length),"D",out id))
                throw new IOException("The native Desktop pipe name is invalid.");
        }
        private static void RequireThread(string thread)
        {Guid id;if(thread==null || !Guid.TryParseExact(thread,"D",out id)) throw new IOException("An exact Desktop chat identity is required.");}
        private void RequireCurrent()
        {if(Native.ProcessStartedUtcTicks(pid)!=birth) throw new IOException("The Desktop account process changed. Ownership remains unchanged.");}
        private NamedPipeClientStream Connect()
        {
            RequireCurrent();
            var pipe=new NamedPipeClientStream(".",channel,PipeDirection.InOut,PipeOptions.Asynchronous);
            try
            {
                pipe.Connect(500);
                if(LocalEnrollmentPipe.PeerProcessId(pipe,false)!=pid) throw new IOException("The native Desktop pipe belongs to another process.");
                RequireCurrent();return pipe;
            }
            catch {pipe.Dispose();throw;}
        }
        public static DesktopHarnessReader Bind(Profile profile,string contextThread)
        {
            RequireThread(contextThread);
            var instances=DesktopRuntime.Inventory().Where(i=>DesktopRuntime.Matches(profile,i)).ToList();
            if(instances.Count!=1) throw new IOException("Exactly one running Desktop window must match this account profile.");
            var instance=instances[0];var birth=Native.ProcessStartedUtcTicks(instance.Pid);
            DesktopRuntime.CheckCompatibility(instance.Exe);
            var matches=new List<DesktopHarnessReader>();
            foreach(var path in Directory.GetFiles(@"\\.\pipe\").Where(p=>Path.GetFileName(p).StartsWith("codex-app-tools-",StringComparison.Ordinal)).Take(65))
            {
                var name=Path.GetFileName(path);
                try
                {
                    var candidate=new DesktopHarnessReader(profile.Id,instance.Pid,birth,name,contextThread);
                    using(var pipe=candidate.Connect()) {} // Peer identity only; no catalog or chat contents.
                    matches.Add(candidate);
                }
                catch(IOException) {}catch(TimeoutException) {}catch(UnauthorizedAccessException) {}
            }
            if(matches.Count!=1) throw new IOException("The account's native app-tools connection is unavailable or ambiguous.");
            return matches[0];
        }
        public DesktopThreadObservation ReadThread(string threadId)
        {
            RequireThread(threadId);
            var request=new JavaScriptSerializer().Serialize(new {id=1,jsonrpc="2.0",method="tools/call",@params=new {
                @namespace="codex_app",tool="read_thread",callerSource="codex",threadId=contextThread,
                callId="dock-observe-"+Guid.NewGuid().ToString("N"),turnId="mcp-turn-dock-observe",
                arguments=new {threadId=threadId,hostId="local",includeTurns=false,includeOutputs=false,maxOutputCharsPerItem=0}}});
            using(var pipe=Connect())
            {
                EnrollmentFrame.Write(pipe,request,1000);
                var response=EnrollmentFrame.Read(pipe,5000,Maximum);
                RequireCurrent();
                var observation=Parse(response,threadId);
                observation.ProfileId=profileId;observation.DesktopPid=pid;observation.DesktopBirth=birth;observation.ObservedUtcTicks=DateTime.UtcNow.Ticks;
                return observation;
            }
        }
        private static Dictionary<string,object> Object(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as Dictionary<string,object> : null;}
        private static string Text(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as string : null;}
        private static object Value(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw : null;}
        internal static DesktopThreadObservation Parse(string response,string expectedThread)
        {
            RequireThread(expectedThread);
            var json=new JavaScriptSerializer {MaxJsonLength=Maximum};
            var frame=json.Deserialize<Dictionary<string,object>>(response);
            if(!Equals(Value(frame,"id"),1) || Text(frame,"jsonrpc")!="2.0" || Value(frame,"error")!=null) throw new IOException("Native Desktop observation failed.");
            var result=Object(frame,"result");var content=Value(result,"contentItems") as IList;
            if(!Equals(Value(result,"success"),true) || content==null || content.Count!=1) throw new IOException("Native Desktop observation is unavailable.");
            var item=content[0] as Dictionary<string,object>;
            if(Text(item,"type")!="inputText" || Text(item,"text")==null) throw new IOException("Native Desktop metadata changed format.");
            var metadata=json.Deserialize<Dictionary<string,object>>(Text(item,"text"));var thread=Object(metadata,"thread");
            if(!Equals(Value(metadata,"schemaVersion"),1) || Text(thread,"id")!=expectedThread || Text(thread,"kind")!="codex" || Text(thread,"hostId")!="local")
                throw new IOException("Native Desktop returned a different chat or host.");
            var status=Text(Object(thread,"status"),"type");var cwd=Text(thread,"cwd");
            if(String.IsNullOrEmpty(status) || status.Length>64 || status.Any(Char.IsControl) || String.IsNullOrWhiteSpace(cwd) || cwd.Length>4096 || cwd.Any(Char.IsControl))
                throw new IOException("Native Desktop activity metadata is incomplete.");
            var root=Path.GetPathRoot(cwd);
            if(String.IsNullOrEmpty(root) || root.Length<3 || !root.EndsWith("\\",StringComparison.Ordinal) || !(root[1]==':' || root.StartsWith("\\\\",StringComparison.Ordinal)))
                throw new IOException("Native Desktop did not identify an absolute workspace.");
            var flags=Value(Object(thread,"status"),"activeFlags") as IList;var copied=new List<string>();
            if(flags!=null)
            {
                if(flags.Count>64) throw new IOException("Native Desktop activity flags exceed the supported bound.");
                foreach(var raw in flags)
                {var flag=raw as string;if(String.IsNullOrEmpty(flag) || flag.Length>64 || flag.Any(Char.IsControl)) throw new IOException("Invalid native activity flag.");copied.Add(flag);}
            }
            else if(Value(Object(thread,"status"),"activeFlags")!=null) throw new IOException("Native activity flags changed format.");
            return new DesktopThreadObservation {ThreadId=expectedThread,WorkingDirectory=cwd,Status=status,ActiveFlags=copied.ToArray()};
        }
    }
}
