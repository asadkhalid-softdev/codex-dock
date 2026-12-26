using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class CommandBrokerTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static Dictionary<string,object> Input(string hook,string cwd,string command=null)
    {
        var value=new Dictionary<string,object> {{"hook_event_name",hook},{"cwd",cwd},{"session_id","session"},{"turn_id","turn"},{"tool_use_id","tool"},{"tool_name","Bash"}};
        if(command!=null) value["tool_input"]=new Dictionary<string,object>{{"command",command},{"description","preserve this field"}};
        return value;
    }
    private static void WaitFor(Func<bool> predicate,string reason)
    {var watch=Stopwatch.StartNew();while(!predicate()) {if(watch.ElapsedMilliseconds>=10000) throw new Exception(reason);Thread.Sleep(20);}}
    private static string RunHook(string root,string account,Dictionary<string,object> input,string fixture=null)
    {
        var executable=Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),"DockHook.exe");
        using(var hook=Process.Start(new ProcessStartInfo(executable,DesktopRuntime.Quote(root)+" "+DesktopRuntime.Quote(account)+
            (fixture==null ? " --broker" : " --fixture "+DesktopRuntime.Quote(fixture)))
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}))
        {
            var output=hook.StandardOutput.ReadToEndAsync();var errors=hook.StandardError.ReadToEndAsync();
            hook.StandardInput.Write(HookDispatcher.AsciiJson(input));hook.StandardInput.Close();
            if(!hook.WaitForExit(5000)) {hook.Kill();throw new Exception("Broker hook fixture timed out.");}
            if(hook.ExitCode!=0) throw new Exception("Hook adapter failed: "+errors.GetAwaiter().GetResult());
            return output.GetAwaiter().GetResult().Trim();
        }
    }
    public static int Run(string root)
    {
        checks=0;
        var state=Path.Combine(root,"broker-state");var folder=Path.Combine(root,"broker-workspace");Directory.CreateDirectory(folder);
        var profiles=new ProfileStore(state);var alpha=profiles.Add("Alpha");var beta=profiles.Add("Beta");
        var helper=Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),"DockEnroll.exe");
        var coordinator=new OwnershipCoordinator(state);
        var otherFolder=Path.Combine(root,"outside-fixture");Directory.CreateDirectory(otherFolder);
        Assert(RunHook(Path.Combine(root,"no-broker"),alpha.Id,Input("PreToolUse",otherFolder,"Write-Output untouched"),folder)=="{}","Fixture adapter leaves calls outside its exact physical workspace unchanged even without a broker");
        using(var own=Process.GetCurrentProcess())
        {
            Func<Profile,CommandHolder> holder=p=>new CommandHolder {Pid=own.Id,Birth=own.StartTime.ToUniversalTime().Ticks};
            var readinessCalls=0;Action<Profile> ready=p=>readinessCalls++;
            var marker=Path.Combine(folder,"broker-body-ran");
            var source="[IO.File]::WriteAllText('"+marker.Replace("'","''")+"','yes'); Start-Sleep -Milliseconds 4000; Write-Output 'broker body'";
            Process shell=null;
            try
            {
                using(var broker=CommandBroker.CreateEnrollmentFixture(profiles,helper,ready,holder))
                {
                    Throws(()=>{using(var duplicate=CommandBroker.CreateEnrollmentFixture(profiles,helper,ready,holder)) {}},"A second broker cannot take over an active registry");
                    var endpoint=new JavaScriptSerializer().Deserialize<BrokerEndpoint>(File.ReadAllText(Path.Combine(state,"command-broker.json")));
                    for(var attempt=0;attempt<16;attempt++) using(var abandoned=LocalEnrollmentPipe.Connect(endpoint.Channel,1000)) {}
                    var admission=RunHook(state,alpha.Id,Input("UserPromptSubmit",folder));
                    Assert(admission=="{}","Hook subprocess admits an owned prompt after disconnected IPC clients; response="+admission+"; broker="+broker.Diagnostic);
                    using(var legacy=LocalEnrollmentPipe.Connect(endpoint.Channel,1000))
                    {
                        EnrollmentFrame.Write(legacy,new JavaScriptSerializer().Serialize(new BrokerRequest {Account=alpha.Id,Input=Input("UserPromptSubmit",folder)}),2000);
                        Assert(EnrollmentFrame.Read(legacy,5000)=="{}","A legacy client receives the complete reply before closing without an acknowledgment");
                    }
                    using(var silent=LocalEnrollmentPipe.Connect(endpoint.Channel,1000))
                    {
                        Thread.Sleep(2300);
                        var afterTimeout=RunHook(state,alpha.Id,Input("UserPromptSubmit",folder));
                        Assert(afterTimeout=="{}","A silent connected peer times out without taking the broker offline; response="+afterTimeout+"; broker="+broker.Diagnostic);
                    }
                    var conflicting=CommandBrokerClient.Send(state,beta.Id,Input("UserPromptSubmit",folder));
                    Assert(conflicting.Contains("block") && coordinator.Read().Leases.Single().Owner==alpha.Id,"A conflicting account receives an explicit block without changing ownership");
                    var response=CommandBrokerClient.Send(state,alpha.Id,Input("PreToolUse",folder,source));
                    Assert(CommandBrokerClient.Send(state,alpha.Id,Input("PreToolUse",folder,source))==response && coordinator.Read().CommandTasks.Count==1,"Retried hook input keeps one command reservation and the same envelope");
                    var parsed=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(response);
                    var output=(Dictionary<string,object>)parsed["hookSpecificOutput"];
                    var updated=(Dictionary<string,object>)output["updatedInput"];
                    Assert((string)updated["description"]=="preserve this field" && !((string)updated["command"]).Contains(source),"Command rewrite preserves other input fields and keeps source out of the envelope");
                    Assert(CommandBrokerClient.Send(state,alpha.Id,Input("PermissionRequest",folder,source))=="{}","Approval hook bookkeeping returns no approval or denial decision");
                    Assert(coordinator.Read().Leases.Single().Tools.Any(t=>t.EndsWith("approval:Bash")),"A pending approval is recorded as activity");
                    var ps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
                    shell=Process.Start(new ProcessStartInfo(ps,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes((string)updated["command"])))
                        {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,RedirectStandardOutput=true,RedirectStandardError=true});
                    WaitFor(()=>File.Exists(marker),"Broker did not enroll and release the shell payload.");
                    Assert(coordinator.Read().CommandTasks.Single().State=="tracking","Broker automatically enrolls the shell before its command body starts");
                    Throws(()=>CommandBrokerClient.Revoke(state,alpha.Id,coordinator.Read().CommandTasks.Single().Id),"A running enrolled command cannot be revoked as an undispatched payload");
                    CommandBrokerClient.Send(state,alpha.Id,Input("PostToolUse",folder));CommandBrokerClient.Send(state,alpha.Id,Input("Stop",folder));
                    coordinator.RequestHandoff(folder,alpha.Id,beta.Id);
                    Throws(()=>coordinator.CompleteHandoff(folder,beta.Id,()=>true),"Active native command membership blocks transfer even after completion hooks");
                    Assert(readinessCalls>=4,"Admission and approval paths invoke the supplied runtime readiness gate");
                }
                Assert(!shell.HasExited,"Stopping the broker does not terminate the active account command");
                Throws(()=>CommandBrokerClient.Send(state,alpha.Id,Input("UserPromptSubmit",folder)),"A stopped broker cannot admit new work through a stale endpoint");
                Assert(RunHook(state,alpha.Id,Input("PreToolUse",folder,source)).Contains("deny"),"The actual hook adapter returns an explicit tool denial while its broker is stopped");
                using(var replacement=CommandBroker.CreateEnrollmentFixture(profiles,helper,ready,holder))
                {
                    var stdout=shell.StandardOutput.ReadToEndAsync();var stderr=shell.StandardError.ReadToEndAsync();
                    if(!shell.WaitForExit(10000)) throw new Exception("Broker fixture command did not finish.");
                    Assert(shell.ExitCode==0 && stdout.GetAwaiter().GetResult().Contains("broker body"),"Command output and success survive broker replacement: "+stderr.GetAwaiter().GetResult());
                    WaitFor(()=>coordinator.Read().CommandTasks.Single().State=="released","Replacement broker did not recover and release the completed command reference.");
                    coordinator.CompleteHandoff(folder,beta.Id,()=>true);
                    Assert(coordinator.Read().Leases.Single().Owner==beta.Id,"A replacement broker reconciles native completion before explicit handoff");
                    Assert(CommandBrokerClient.Send(state,alpha.Id,Input("UserPromptSubmit",folder)).Contains("block"),"The former owner cannot resume in the transferred checkout");
                }
                using(var gated=CommandBroker.CreateEnrollmentFixture(profiles,helper,p=>{throw new IOException("Runtime compatibility is unverified.");},holder))
                    Assert(CommandBrokerClient.Send(state,beta.Id,Input("UserPromptSubmit",folder)).Contains("Runtime compatibility is unverified"),"Unverified runtime policy returns an explicit admission block");
            }
            finally {if(shell!=null) {if(!shell.HasExited) {shell.Kill();shell.WaitForExit(3000);}shell.Dispose();}}
        }
        Revocation(root);
        return checks;
    }

    private static void RunRejectedEnvelope(string envelope,string folder)
    {
        var ps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
        using(var shell=Process.Start(new ProcessStartInfo(ps,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(envelope)))
            {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,RedirectStandardOutput=true,RedirectStandardError=true}))
        {
            var output=shell.StandardOutput.ReadToEndAsync();var errors=shell.StandardError.ReadToEndAsync();
            if(!shell.WaitForExit(5000)) {shell.Kill();throw new Exception("A revoked envelope did not fail promptly.");}
            Assert(shell.ExitCode!=0 && !output.GetAwaiter().GetResult().Contains("MUST-NOT-DISPATCH"),"A previously issued envelope cannot dispatch revoked source: "+errors.GetAwaiter().GetResult());
        }
    }
    private static string Envelope(string response)
    {
        var parsed=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(response);
        return (string)((Dictionary<string,object>)((Dictionary<string,object>)parsed["hookSpecificOutput"])["updatedInput"])["command"];
    }
    private static void Revocation(string root)
    {
        var state=Path.Combine(root,"broker-revocation");var folder=Path.Combine(root,"revocation-workspace");Directory.CreateDirectory(folder);
        var profiles=new ProfileStore(state);var alpha=profiles.Add("Alpha");var beta=profiles.Add("Beta");
        var coordinator=new OwnershipCoordinator(state);
        var helper=Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),"DockEnroll.exe");
        using(var own=Process.GetCurrentProcess())
        {
            Func<Profile,CommandHolder> holder=p=>new CommandHolder {Pid=own.Id,Birth=own.StartTime.ToUniversalTime().Ticks};
            string envelope;string id;
            using(var broker=CommandBroker.CreateEnrollmentFixture(profiles,helper,p=>{},holder))
            {
                CommandBrokerClient.Send(state,alpha.Id,Input("UserPromptSubmit",folder));
                envelope=Envelope(CommandBrokerClient.Send(state,alpha.Id,Input("PreToolUse",folder,"Write-Output 'MUST-NOT-DISPATCH'")));
                id=coordinator.Read().CommandTasks.Single().Id;
                Throws(()=>CommandBrokerClient.Revoke(state,beta.Id,id),"Another profile cannot revoke the selected account's reservation");
                CommandBrokerClient.Revoke(state,alpha.Id,id);
                Assert(coordinator.Read().CommandTasks.Single().State=="cancelled","Live broker commits a no-dispatch revocation before dropping the source mapping");
                RunRejectedEnvelope(envelope,folder);
                coordinator.RequestHandoff(folder,alpha.Id,beta.Id);
                Throws(()=>coordinator.CompleteHandoff(folder,beta.Id,()=>true),"Revocation does not silently finish an active model turn or tool");
                CommandBrokerClient.Send(state,alpha.Id,Input("PostToolUse",folder));CommandBrokerClient.Send(state,alpha.Id,Input("Stop",folder));
                coordinator.CompleteHandoff(folder,beta.Id,()=>true);
                Assert(coordinator.Read().Leases.Single().Owner==beta.Id,"A live revoked command permits handoff only after lifecycle completion");
            }
            // Use another tool identity after returning ownership. The old
            // cancelled invocation must not be reused to dispatch a new body.
            coordinator.RequestHandoff(folder,beta.Id,alpha.Id);coordinator.CompleteHandoff(folder,alpha.Id,()=>true);
            var next=Input("PreToolUse",folder,"Write-Output 'MUST-NOT-DISPATCH'");next["tool_use_id"]="after-restart";
            using(var broker=CommandBroker.CreateEnrollmentFixture(profiles,helper,p=>{},holder))
            {
                envelope=Envelope(CommandBrokerClient.Send(state,alpha.Id,next));
                CommandBrokerClient.Send(state,alpha.Id,Input("PermissionRequest",folder));
                id=coordinator.Read().CommandTasks.Last().Id;
            }
            using(var replacement=CommandBroker.CreateEnrollmentFixture(profiles,helper,p=>{},holder))
            {
                var task=coordinator.Read().CommandTasks.Single(t=>t.Id==id);
                Assert(task.State=="cancelled" && task.Resolved && !task.ProvedEmpty,"Replacement broker revokes an abandoned withheld payload without claiming kernel emptiness");
                Assert(coordinator.Read().Leases.Single().Tools.Any(t=>t.EndsWith("approval:Bash")),"Broker restart preserves a pending approval marker");
                RunRejectedEnvelope(envelope,folder);
                coordinator.RequestHandoff(folder,alpha.Id,beta.Id);
                Throws(()=>coordinator.CompleteHandoff(folder,beta.Id,()=>true),"An unresolved approval still blocks handoff after payload revocation");
                var done=Input("PostToolUse",folder);done["tool_use_id"]="after-restart";
                CommandBrokerClient.Send(state,alpha.Id,done);CommandBrokerClient.Send(state,alpha.Id,Input("Stop",folder));
                coordinator.CompleteHandoff(folder,beta.Id,()=>true);
                Assert(coordinator.Read().Leases.Single().Owner==beta.Id,"Completed lifecycle events resolve a revoked approval after broker replacement");
            }
        }
    }
}
