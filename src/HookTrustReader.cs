using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class HookTrustSnapshot
    {
        public Dictionary<string,object> Hooks;
        public bool FeatureEnabled;
    }
    // Owns a private metadata connection only. No turn, tool, approval,
    // enable/disable, or trust mutation method is available here.
    internal sealed class HookTrustReader
    {
        private readonly Func<ProcessStartInfo> start;
        private readonly int timeout;
        public HookTrustReader(string core,Profile profile,string cwd) : this(()=>{
            var info=new ProcessStartInfo(core,"app-server") {WorkingDirectory=Path.GetFullPath(cwd)};
            info.EnvironmentVariables["CODEX_HOME"]=AccountIdentity.Home(profile);
            if(!profile.IsDefault) info.EnvironmentVariables["CODEX_SQLITE_HOME"]=Path.Combine(AccountIdentity.Home(profile),"sqlite");
            else info.EnvironmentVariables.Remove("CODEX_SQLITE_HOME");
            return info;
        },15000) {}
        internal HookTrustReader(Func<ProcessStartInfo> start,int timeout) {this.start=start;this.timeout=timeout;}
        public HookTrustSnapshot Read(string cwd,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var info=start();info.UseShellExecute=false;info.CreateNoWindow=true;
            info.RedirectStandardInput=true;info.RedirectStandardOutput=true;info.RedirectStandardError=true;
            using(var process=new Process {StartInfo=info})
            {
                process.Start();
                process.StandardError.BaseStream.CopyToAsync(Stream.Null).ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                var json=new JavaScriptSerializer {MaxJsonLength=4*1024*1024};var lines=new AppServerTurnReader.BoundedLines(process.StandardOutput);
                var clock=Stopwatch.StartNew();var id=0;
                try
                {
                    Func<string,object,Dictionary<string,object>> call=(method,parameters)=>{
                        if(method!="initialize" && method!="hooks/list" && method!="config/read") throw new IOException("Unsupported hook-readiness metadata method.");
                        var requestId=++id;cancel.ThrowIfCancellationRequested();
                        process.StandardInput.WriteLine(json.Serialize(new {id=requestId,method=method,@params=parameters}));process.StandardInput.Flush();
                        for(var messages=0;messages<256;messages++)
                        {
                            var remaining=timeout-(int)clock.ElapsedMilliseconds;
                            if(remaining<=0) throw new TimeoutException("Hook trust verification timed out. New managed work remains blocked.");
                            var pending=lines.Read();pending.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                            if(!pending.Wait(remaining,cancel)) throw new TimeoutException("Hook trust verification timed out. New managed work remains blocked.");
                            var line=pending.GetAwaiter().GetResult();
                            if(line==null) throw new IOException("The hook-readiness metadata connection closed.");
                            Dictionary<string,object> message;
                            try {message=json.Deserialize<Dictionary<string,object>>(line);}
                            catch(ArgumentException) {throw new IOException("Invalid hook-readiness response.");}
                            catch(InvalidOperationException) {throw new IOException("Invalid hook-readiness response.");}
                            object responseId,raw;
                            if(message==null) throw new IOException("Invalid hook-readiness response.");
                            if(!message.TryGetValue("id",out responseId)) continue;
                            if(!(responseId is int) || (int)responseId!=requestId || message.ContainsKey("error") || !message.TryGetValue("result",out raw) || !(raw is Dictionary<string,object>))
                                throw new IOException("The backend could not verify the exact hook registration.");
                            return (Dictionary<string,object>)raw;
                        }
                        throw new IOException("Too many unrelated hook-readiness messages.");
                    };
                    call("initialize",new {clientInfo=new {name="codex_dock_hook_readiness",version="0.1"},capabilities=new {experimentalApi=true}});
                    process.StandardInput.WriteLine("{\"method\":\"initialized\",\"params\":{}}");process.StandardInput.Flush();
                    var hooks=call("hooks/list",new {cwds=new[]{Path.GetFullPath(cwd)}});
                    var config=call("config/read",new {cwd=Path.GetFullPath(cwd),includeLayers=false});object configRaw;
                    if(!config.TryGetValue("config",out configRaw) || !(configRaw is Dictionary<string,object>)) throw new IOException("Unsupported hook feature configuration.");
                    var fields=(Dictionary<string,object>)configRaw;var enabled=true;
                    // Hooks are stable and enabled by default in the pinned
                    // runtime. An explicit false override still blocks setup.
                    if(fields.TryGetValue("features",out configRaw) && configRaw!=null)
                    {
                        var features=configRaw as Dictionary<string,object>;
                        if(features==null) throw new IOException("Unsupported hook feature configuration.");
                        if(features.TryGetValue("hooks",out configRaw))
                        {if(!(configRaw is bool)) throw new IOException("Unsupported hook feature configuration.");enabled=(bool)configRaw;}
                    }
                    return new HookTrustSnapshot {Hooks=hooks,FeatureEnabled=enabled};
                }
                finally
                {
                    try {process.StandardInput.Close();}catch(IOException) {}
                    if(!process.WaitForExit(200)) {process.Kill();process.WaitForExit(1500);}
                }
            }
        }
    }
}
