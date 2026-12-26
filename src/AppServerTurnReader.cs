using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class ActivitySet
    {
        public HashSet<string> Turns=new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> Commands=new HashSet<string>(StringComparer.Ordinal);
        // Observation only: absent/ephemeral records supply no completion proof.
        public HashSet<string> UnavailableTurns=new HashSet<string>(StringComparer.Ordinal);
        public bool Valid()
        {
            return Turns!=null && Commands!=null && UnavailableTurns!=null && Turns.Count+Commands.Count+UnavailableTurns.Count<=1024 &&
                Turns.All(k=>ValidKey(k,2)) && Commands.All(k=>ValidKey(k,3)) &&
                UnavailableTurns.All(k=>ValidKey(k,2) && !Turns.Contains(k));
        }
        private static bool ValidKey(string key,int parts)
        {return key!=null && key.Split('|').Length==parts && key.Split('|').All(p=>!String.IsNullOrEmpty(p));}
    }
    internal interface IActivityCompletionReader
    {
        ActivitySet ReadActivity(ActivitySet request,CancellationToken cancellation);
    }

    // This connection can initialize and read saved activity only. It never
    // resumes a thread, starts a turn, executes a tool, or changes hook trust.
    internal sealed class AppServerTurnReader : IActivityCompletionReader
    {
        private readonly Func<ProcessStartInfo> start;
        private readonly int timeout;
        private sealed class MetadataUnavailable : IOException
        {public MetadataUnavailable() : base("The backend could not verify this session's recorded turns.") {}}
        internal sealed class BoundedLines
        {
            private readonly TextReader reader;
            private readonly char[] buffer=new char[4096];
            private int position,count;
            public BoundedLines(TextReader reader) {this.reader=reader;}
            public async Task<string> Read()
            {
                var line=new StringBuilder();
                while(true)
                {
                    if(position==count)
                    {
                        count=await reader.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false);position=0;
                        if(count==0) return line.Length==0 ? null : line.ToString();
                    }
                    var end=Array.IndexOf(buffer,'\n',position,count-position);
                    var take=(end<0 ? count : end)-position;
                    if(line.Length+take>4*1024*1024) throw new IOException("Saved activity exceeds the bounded metadata response size.");
                    line.Append(buffer,position,take);position+=take;
                    if(end<0) continue;
                    position++;
                    if(line.Length>0 && line[line.Length-1]=='\r') line.Length--;
                    return line.ToString();
                }
            }
        }
        public AppServerTurnReader(string executable,string home,string cwd,bool isolated)
            : this(()=>
            {
                var info=new ProcessStartInfo(Path.GetFullPath(executable),"app-server")
                {WorkingDirectory=Path.GetFullPath(cwd)};
                info.EnvironmentVariables["CODEX_HOME"]=Path.GetFullPath(home);
                if(isolated) info.EnvironmentVariables["CODEX_SQLITE_HOME"]=Path.Combine(Path.GetFullPath(home),"sqlite");
                else info.EnvironmentVariables.Remove("CODEX_SQLITE_HOME");
                return info;
            },15000) {}
        internal AppServerTurnReader(Func<ProcessStartInfo> start,int timeout)
        {this.start=start;this.timeout=timeout;}

        public HashSet<string> Read(IEnumerable<string> keys,CancellationToken cancellation)
        {return ReadActivity(new ActivitySet {Turns=new HashSet<string>(keys,StringComparer.Ordinal)},cancellation).Turns;}

        public ActivitySet ReadActivity(ActivitySet request,CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if(request==null || !request.Valid()) throw new IOException("Invalid or excessive recorded activity identities. Ownership remains unchanged.");
            var requested=new HashSet<string>(request.Turns,StringComparer.Ordinal);
            var commands=new HashSet<string>(request.Commands,StringComparer.Ordinal);
            var result=new ActivitySet();
            if(requested.Count==0 && commands.Count==0) return result;
            var info=start();info.UseShellExecute=false;info.CreateNoWindow=true;
            info.RedirectStandardInput=true;info.RedirectStandardOutput=true;info.RedirectStandardError=true;
            using(var process=new Process {StartInfo=info})
            {
                process.Start();
                // Drain bytes without accumulating stderr lines or retaining
                // diagnostics that could contain command output.
                process.StandardError.BaseStream.CopyToAsync(Stream.Null).ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                var lines=new BoundedLines(process.StandardOutput);
                var clock=Stopwatch.StartNew();var json=new JavaScriptSerializer {MaxJsonLength=4*1024*1024};var id=0;
                try
                {
                    Func<string,object,Dictionary<string,object>> call=(method,parameters)=>
                    {
                        if(method!="initialize" && method!="thread/turns/list" && method!="thread/items/read") throw new IOException("Unsupported metadata method.");
                        var requestId=++id;
                        cancellation.ThrowIfCancellationRequested();
                        process.StandardInput.WriteLine(json.Serialize(new {id=requestId,method=method,@params=parameters}));process.StandardInput.Flush();
                        for(var messages=0;messages<256;messages++)
                        {
                            var remaining=timeout-(int)clock.ElapsedMilliseconds;
                            if(remaining<=0) throw new TimeoutException("Turn metadata timed out. Ownership remains unchanged.");
                            var read=lines.Read();
                            read.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                            if(!read.Wait(remaining,cancellation)) throw new TimeoutException("Turn metadata timed out. Ownership remains unchanged.");
                            var line=read.GetAwaiter().GetResult();
                            if(line==null) throw new IOException("The turn metadata connection closed.");
                            var message=json.Deserialize<Dictionary<string,object>>(line);object responseId;
                            if(message==null) throw new IOException("Invalid turn metadata response.");
                            if(!message.TryGetValue("id",out responseId)) continue;
                            if(!(responseId is int) || (int)responseId!=requestId) throw new IOException("Unexpected turn metadata response identity.");
                            object value;
                            if(message.ContainsKey("error")) throw new MetadataUnavailable();
                            if(!message.TryGetValue("result",out value) || !(value is Dictionary<string,object>))
                                throw new IOException("The backend could not verify recorded turns.");
                            return (Dictionary<string,object>)value;
                        }
                        throw new IOException("Too many unrelated metadata messages.");
                    };
                    call("initialize",new {clientInfo=new {name="codex_dock_turn_metadata",version="0.1"},capabilities=new {experimentalApi=true}});
                    process.StandardInput.WriteLine("{\"method\":\"initialized\",\"params\":{}}");process.StandardInput.Flush();
                    foreach(var session in requested.GroupBy(k=>k.Split('|')[0]))
                    {
                        string cursor=null;var cursors=new HashSet<string>();var seen=new HashSet<string>();
                        var remaining=new HashSet<string>(session);
                        try
                        {
                        for(var page=0;page<20;page++)
                        {
                            var response=call("thread/turns/list",new {threadId=session.Key,cursor=cursor,limit=100,sortDirection="desc",itemsView="notLoaded"});
                            object raw;var data=response.TryGetValue("data",out raw) ? raw as System.Collections.IList : null;
                            if(data==null) throw new IOException("Unsupported turn metadata schema.");
                            foreach(var item in data)
                            {
                                var turn=item as Dictionary<string,object>;
                                var turnId=Text(turn,"id");var status=Text(turn,"status");
                                if(String.IsNullOrEmpty(turnId) || turnId.Contains("|") || !seen.Add(turnId) ||
                                    !new[]{"completed","interrupted","failed","inProgress"}.Contains(status)) throw new IOException("Unsupported or inconsistent turn metadata.");
                                var key=session.Key+"|"+turnId;
                                if(remaining.Remove(key) && status!="inProgress") result.Turns.Add(key);
                            }
                            if(!response.TryGetValue("nextCursor",out raw) || (raw!=null && !(raw is string))) throw new IOException("Unsupported turn pagination schema.");
                            cursor=raw as string;
                            if(remaining.Count==0 || cursor==null) break;
                            if(String.IsNullOrEmpty(cursor) || !cursors.Add(cursor)) throw new IOException("Repeated turn metadata cursor.");
                        }
                        }
                        // Missing/ephemeral sessions are not terminal proof;
                        // they need not prevent checking other exact sessions.
                        catch(MetadataUnavailable) {}
                        result.UnavailableTurns.UnionWith(remaining);
                    }
                    foreach(var group in commands.GroupBy(k=>String.Join("|",k.Split('|').Take(2))))
                    {
                        var parts=group.Key.Split('|');var keys=group.ToList();var seen=new HashSet<string>(StringComparer.Ordinal);
                        for(var offset=0;offset<keys.Count;offset+=100)
                        {
                            var ids=new HashSet<string>(keys.Skip(offset).Take(100).Select(k=>k.Split('|')[2]),StringComparer.Ordinal);
                            try
                            {
                                // Request only the exact saved command IDs, not
                                // other chat items. Output is never retained or
                                // logged; the bounded response is discarded.
                                var response=call("thread/items/read",new {threadId=parts[0],turnId=parts[1],itemIds=ids.ToArray()});
                                object raw;var data=response.TryGetValue("data",out raw) ? raw as System.Collections.IList : null;
                                if(data==null) throw new IOException("Unsupported command completion schema.");
                                foreach(var row in data)
                                {
                                    var entry=row as Dictionary<string,object>;
                                    var item=entry!=null && entry.TryGetValue("item",out raw) ? raw as Dictionary<string,object> : null;
                                    var itemId=Text(item,"id");var status=Text(item,"status");
                                    if(Text(entry,"turnId")!=parts[1] || !ids.Contains(itemId) || !seen.Add(itemId) || Text(item,"type")!="commandExecution" ||
                                        !new[]{"inProgress","completed","failed","declined"}.Contains(status)) throw new IOException("Unsupported or inconsistent command completion metadata.");
                                    if(status!="inProgress") result.Commands.Add(group.Key+"|"+itemId);
                                }
                            }
                            catch(MetadataUnavailable) {} // Missing saved items never supply proof.
                        }
                    }
                    return result;
                }
                finally
                {
                    // This is our private, read-only connection process, never
                    // the Desktop backend or a model/tool process.
                    try {process.StandardInput.Close();}catch(IOException) {}
                    if(!process.WaitForExit(500)) {process.Kill();process.WaitForExit(2000);}
                }
            }
        }
        private static string Text(Dictionary<string,object> value,string key)
        {object raw;return value!=null && value.TryGetValue(key,out raw) ? raw as string : null;}
    }
}
