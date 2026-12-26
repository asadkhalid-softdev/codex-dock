using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal enum HarnessLossReason {Unverified,CoreExited,NotificationFilters,UnmatchedResponse,UnmatchedTurn,UnmatchedItem,UnmatchedRequest,InvalidRecord,OversizedRecord,InvalidUtf8,SnapshotUnavailable,ObserverBackpressure,AdmissionBinding,UnadmittedTurn}
    internal sealed class HarnessActivitySnapshot
    {
        public long Sequence {get;set;}
        public bool Initialized {get;set;}
        public bool ObservationLost {get;set;}
        public string[] LossReasons {get;set;}
        public bool CoreExited {get;set;}
        public string[] Turns {get;set;}
        public string[] Items {get;set;}
        public string[] ServerRequests {get;set;}
        public string[] PendingClientRequests {get;set;}
        public HarnessThreadObservation[] Threads {get;set;}
        public HarnessProviderObservation[] Providers {get;set;}
    }
    internal sealed class HarnessThreadObservation
    {
        public string Id {get;set;}
        public string WorkingDirectory {get;set;}
        public string Status {get;set;}
        public bool WorkspaceKnown {get;set;}
        public bool WorkspacePending {get;set;}
    }

    // Copies lifecycle identities only. No prompt, command, argument, output,
    // approval decision, or auth payload is retained in the snapshot.
    // This is observed protocol activity, not a descendant/native-idle proof.
    internal sealed class HarnessActivity
    {
        private readonly object gate=new object();
        internal readonly HarnessWorkspaceTracker Workspaces=new HarnessWorkspaceTracker();
        private readonly HashSet<string> turns=new HashSet<string>();
        private readonly HashSet<string> items=new HashSet<string>();
        private readonly Dictionary<string,string> client=new Dictionary<string,string>();
        private readonly Dictionary<string,string> server=new Dictionary<string,string>();
        private readonly Dictionary<string,HarnessThreadObservation> threads=new Dictionary<string,HarnessThreadObservation>();
        private readonly HarnessProviderStartup providers=new HarnessProviderStartup();
        private long sequence;
        private bool initialized,lost,exited;
        private readonly HashSet<string> lossReasons=new HashSet<string>();
        private static readonly HashSet<string> informationalFilters=new HashSet<string>(new[]{
            "thread/project/updated","thread/prediction/updated","rawResponseItem/completed","command/exec/outputDelta","project/changed",
            "externalAgentConfig/import/progress","thread/compacted","windows/worldWritableWarning","modelProvider/authRecoveryStarted",
            "modelProvider/authRecoveryCompleted","authStatusChange","loginChatGptComplete","thread/closed","thread/reverted",
            "rawResponse/completed","warning","turn/diff/updated"},StringComparer.Ordinal);
        private static bool SupportedFilter(object value)
        {
            var name=value as string;
            return name!=null && name.Length<=128 && name.All(c=>Char.IsLetterOrDigit(c) || c=='/' || c=='_' || c=='.' || c=='-') &&
                (name.StartsWith("codex/event/",StringComparison.Ordinal) || informationalFilters.Contains(name));
        }
        private static string Text(Dictionary<string,object> value,string name)
        {object raw;return value!=null && value.TryGetValue(name,out raw) ? raw as string : null;}
        private static Dictionary<string,object> Object(Dictionary<string,object> value,string name)
        {object raw;return value!=null && value.TryGetValue(name,out raw) ? raw as Dictionary<string,object> : null;}
        private static string Part(string value)
        {
            if(String.IsNullOrEmpty(value) || value.Length>256 || value.Contains("|") || value.Any(Char.IsControl)) throw new FormatException();
            return value;
        }
        private static string RequestId(object value)
        {
            if(value is string) return "s:"+Part((string)value);
            if(value is int || value is long) return "n:"+Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture);
            throw new FormatException();
        }
        private static string Turn(Dictionary<string,object> parameters,string turn)
        {return Part(Text(parameters,"threadId"))+"|"+Part(turn);}
        private static bool Execution(string kind)
        {return new[]{"commandExecution","fileChange","mcpToolCall","dynamicToolCall","collabAgentToolCall"}.Contains(kind);}
        private void Fail(HarnessLossReason reason) {lost=true;lossReasons.Add(reason.ToString());}
        public void Lost(HarnessLossReason reason=HarnessLossReason.Unverified) {lock(gate) {Fail(reason);sequence++;}}
        public void Closed() {lock(gate) {exited=true;Fail(HarnessLossReason.CoreExited);sequence++;}}
        private HarnessThreadObservation Thread(string id)
        {
            id=Part(id);HarnessThreadObservation thread;
            if(!threads.TryGetValue(id,out thread))
            {
                if(threads.Count>=512) throw new FormatException();
                thread=new HarnessThreadObservation {Id=id,Status="unknown"};threads.Add(id,thread);
            }
            return thread;
        }
        private void Metadata(Dictionary<string,object> value)
        {
            if(value==null) return;
            var thread=Thread(Text(value,"id"));var cwd=Text(value,"cwd");
            if(cwd!=null) {if(cwd.Length>4096 || cwd.Any(Char.IsControl)) throw new FormatException();thread.WorkingDirectory=cwd;}
            var status=Text(Object(value,"status"),"type");if(status!=null) thread.Status=Part(status);
        }
        public void Observe(bool fromFrontend,string line)
        {
            try
            {
                var message=new JavaScriptSerializer {MaxJsonLength=4*1024*1024}.Deserialize<Dictionary<string,object>>(line);
                if(message==null) throw new FormatException();
                lock(gate)
                {
                    sequence++;
                    Workspaces.Observe(fromFrontend,message);
                    var method=Text(message,"method");var parameters=Object(message,"params");object raw;
                    var hasId=message.TryGetValue("id",out raw);var id=hasId ? RequestId(raw) : null;
                    if(fromFrontend)
                    {
                        if(method!=null && hasId)
                        {
                            if(client.Count>=2048 || client.ContainsKey(id)) throw new FormatException();
                            client.Add(id,Part(method));
                            if(method=="initialize")
                            {
                                var capabilities=Object(parameters,"capabilities");object excluded;
                                if(capabilities!=null && capabilities.TryGetValue("optOutNotificationMethods",out excluded) && excluded!=null)
                                {
                                    var methods=excluded as System.Collections.IList;
                                    // The pinned Desktop suppresses legacy and
                                    // informational messages. They are never
                                    // completion evidence in this observer;
                                    // required lifecycle channels must remain.
                                    if(methods==null || methods.Count>256 || methods.Cast<object>().Any(value=>!SupportedFilter(value))) Fail(HarnessLossReason.NotificationFilters);
                                }
                            }
                        }
                        else if(hasId)
                        {
                            // Approval work remains pending until the harness
                            // emits serverRequest/resolved, not just a reply.
                            string pending;
                            if(server.TryGetValue(id,out pending) && !pending.EndsWith("/requestApproval",StringComparison.Ordinal)) server.Remove(id);
                        }
                        return;
                    }
                    if(hasId && method==null)
                    {
                        string request;
                        if(client.TryGetValue(id,out request))
                        {
                            client.Remove(id);
                            if(request=="initialize" && (!message.TryGetValue("error",out raw) || raw==null)) initialized=true;
                            if(request=="thread/start" || request=="thread/resume" || request=="thread/fork" || request=="thread/read") Metadata(Object(Object(message,"result"),"thread"));
                        }
                        else Fail(HarnessLossReason.UnmatchedResponse);
                        return;
                    }
                    if(hasId)
                    {
                        if(server.Count>=2048 || server.ContainsKey(id)) throw new FormatException();
                        server.Add(id,Part(method));return;
                    }
                    if(method=="mcpServer/startupStatus/updated") providers.Observe(parameters,sequence);
                    else if(method=="thread/started") Metadata(Object(parameters,"thread"));
                    else if(method=="thread/settings/updated") Thread(Text(parameters,"threadId"));
                    else if(method=="thread/status/changed") Thread(Text(parameters,"threadId")).Status=Part(Text(Object(parameters,"status"),"type"));
                    else if(method=="thread/closed") Thread(Text(parameters,"threadId")).Status="notLoaded";
                    else if(method=="turn/started" || method=="turn/completed")
                    {
                        var turn=Object(parameters,"turn");var key=Turn(parameters,Text(turn,"id"));
                        if(method=="turn/started") {if(turns.Count>=4096) throw new FormatException();turns.Add(key);}
                        else if(!turns.Remove(key)) Fail(HarnessLossReason.UnmatchedTurn);
                    }
                    else if(method=="item/started" || method=="item/completed")
                    {
                        var item=Object(parameters,"item");var kind=Part(Text(item,"type"));
                        var key=Turn(parameters,Text(parameters,"turnId"))+"|"+Part(Text(item,"id"));
                        var status=Text(item,"status");
                        if(method=="item/started" || status=="inProgress") {if(items.Count>=4096) throw new FormatException();items.Add(key);}
                        else
                        {
                            if(Execution(kind) && !new[]{"completed","failed","declined"}.Contains(status)) throw new FormatException();
                            if(!items.Remove(key) && Execution(kind)) Fail(HarnessLossReason.UnmatchedItem);
                        }
                    }
                    else if(method=="serverRequest/resolved")
                    {
                        if(parameters==null || !parameters.TryGetValue("requestId",out raw) || !server.Remove(RequestId(raw))) Fail(HarnessLossReason.UnmatchedRequest);
                    }
                }
            }
            catch(Exception) {Lost(HarnessLossReason.InvalidRecord);} // Never changes the wire.
        }
        internal bool ObserveAdmitted(Dictionary<string,object> message,HarnessWorkspaceChoice workspace)
        {
            lock(gate)
            {
                if(!Workspaces.Current(workspace)) return false;
                Observe(true,new JavaScriptSerializer {MaxJsonLength=128*1024}.Serialize(message));return true;
            }
        }
        private HarnessThreadObservation Snapshot(HarnessThreadObservation thread)
        {
            var workspace=Workspaces.Read(thread.Id);
            return new HarnessThreadObservation {Id=thread.Id,Status=thread.Status,
                WorkingDirectory=workspace.Known ? workspace.WorkingDirectory : workspace.Changed ? null : thread.WorkingDirectory,
                WorkspaceKnown=workspace.Known,WorkspacePending=workspace.Pending};
        }
        public HarnessActivitySnapshot Read()
        {
            lock(gate) return new HarnessActivitySnapshot {Sequence=sequence,Initialized=initialized,ObservationLost=lost,LossReasons=lossReasons.OrderBy(x=>x).ToArray(),CoreExited=exited,
                Turns=turns.OrderBy(x=>x).ToArray(),Items=items.OrderBy(x=>x).ToArray(),ServerRequests=server.Keys.OrderBy(x=>x).ToArray(),PendingClientRequests=client.Keys.OrderBy(x=>x).ToArray(),
                Threads=threads.Values.OrderBy(x=>x.Id).Select(Snapshot).ToArray(),Providers=providers.Read()};
        }
    }
}
