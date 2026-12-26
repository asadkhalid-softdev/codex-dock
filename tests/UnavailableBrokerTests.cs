using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class UnavailableBrokerTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static Dictionary<string,object> Input(string hook,string folder)
    {return new Dictionary<string,object>{{"hook_event_name",hook},{"cwd",folder},{"session_id","session"},{"turn_id","turn"},{"tool_use_id","tool"},{"tool_name","Bash"},{"agent_id","child"}};}
    internal static int Run(string root)
    {
        checks=0;
        var profiles=ProviderStateTests.Profiles(Path.Combine(root,"unavailable-channel"));
        var folder=Path.Combine(root,"unavailable-workspace");Directory.CreateDirectory(folder);
        var coordinator=new OwnershipCoordinator(profiles.Root);
        coordinator.BeginTurn("alpha",folder,"session","turn");coordinator.BeforeTool("alpha",folder,"session","turn","tool");
        coordinator.ChildActivity("alpha","session","turn","child",true);
        using(var self=Process.GetCurrentProcess()) coordinator.ReserveCommand("alpha",folder,"session","pending","command","fixture bytes",self.Id,self.StartTime.ToUniversalTime().Ticks);
        coordinator.RequestHandoff(folder,"alpha","beta");
        var ledger=Path.Combine(profiles.Root,"ownership.json");var before=File.ReadAllText(ledger);
        var configuration=Path.Combine(profiles.Root,"fixture-config.json");File.WriteAllText(configuration,"retain the user's disabled settings");
        const string reason="Checkout protection is unavailable after the runtime update. Enabled Dock hooks block new work.";
        using(var protection=CheckoutProtection.StartConfigured(profiles,()=>{throw new IOException(reason);}))
        {
            var endpoint=new JavaScriptSerializer().Deserialize<BrokerEndpoint>(File.ReadAllText(Path.Combine(profiles.Root,"command-broker.json")));
            Assert(Native.ProcessAlive(endpoint.Pid,endpoint.Birth),"Unavailable startup publishes a live PID/creation-bound diagnostic endpoint.");
            var status=protection.Read();
            Assert(!status.NativeTracking && status.Diagnostic.Contains(reason),"Diagnostic status never advertises native tracking or hides the failure reason.");
            Assert(status.ReadinessErrors.Count==2 && status.ReadinessErrors.Values.All(v=>v.Contains(reason)),"Both profiles report unavailable admission explicitly.");
            foreach(var hook in new[]{"UserPromptSubmit","PreToolUse","PermissionRequest"})
            {
                var response=CommandBrokerClient.Send(profiles.Root,"alpha",Input(hook,folder));
                Assert(response.Contains(reason) && !response.Contains("timed out"),"An enabled "+hook+" receives an explicit failure instead of waiting for a missing server.");
                var result=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(response);
                Assert(hook=="UserPromptSubmit" ? Convert.ToString(result["decision"])=="block" : result.ContainsKey("hookSpecificOutput"),"Unavailable "+hook+" uses the event-specific denial schema.");
            }
            foreach(var hook in new[]{"PostToolUse","Stop","Interrupt","SubagentStart","SubagentStop","SessionStart","SessionEnd"})
                Assert(CommandBrokerClient.Send(profiles.Root,"alpha",Input(hook,folder))=="{}","Unavailable "+hook+" does not force continuation or alter lifecycle barriers.");
            Throws(()=>protection.Request("alpha",folder,"beta"),"A diagnostic channel cannot start or alter handoff.");
            Throws(()=>protection.Cancel("alpha",folder),"A diagnostic channel cannot cancel a saved handoff.");
            Throws(()=>protection.Complete("alpha",folder,"beta"),"A diagnostic channel cannot transfer ownership.");
            Throws(()=>CommandBrokerClient.ReserveHarnessThread(profiles.Root,"alpha",folder,"new-chat"),"A diagnostic channel cannot admit a provisional chat.");
            Throws(()=>CommandBrokerClient.ReserveHarnessTurn(profiles.Root,"alpha",folder,"chat","new-turn"),"A diagnostic channel cannot admit a model turn.");
            var hookExecutable=Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),"DockHook.exe");
            if(File.Exists(hookExecutable))
            using(var hook=Process.Start(new ProcessStartInfo(hookExecutable,DesktopRuntime.Quote(profiles.Root)+" alpha --broker")
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}))
            {
                var output=hook.StandardOutput.ReadToEndAsync();var errors=hook.StandardError.ReadToEndAsync();
                hook.StandardInput.Write(HookDispatcher.AsciiJson(Input("UserPromptSubmit",folder)));hook.StandardInput.Close();
                if(!hook.WaitForExit(5000)) {hook.Kill();throw new Exception("Owned unavailable hook fixture did not return.");}
                Assert(hook.ExitCode==0 && output.GetAwaiter().GetResult().Contains(reason),"The actual hook executable receives the diagnostic response over the unchanged broker protocol.");
                errors.GetAwaiter().GetResult();
            }
            Thread.Sleep(300);
            Assert(File.ReadAllText(ledger)==before,"Diagnostic startup, completion hooks and idle polling do not reconcile, revoke or change the ownership ledger.");
            Assert(coordinator.Read().CommandTasks.Single().State=="pending","Unavailable startup preserves an undispatched enrollment reservation.");
            Assert(File.ReadAllText(configuration)=="retain the user's disabled settings","Unavailable startup never rewrites profile configuration.");
        }
        Assert(!File.Exists(Path.Combine(profiles.Root,"command-broker.json")),"The diagnostic server removes only its owned descriptor when stopped.");
        Assert(File.ReadAllText(ledger)==before,"Stopping a diagnostic channel also preserves the ledger.");
        var stale=Path.Combine(root,"retained-dead-broker");Directory.CreateDirectory(stale);
        using(var child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--enrollment-descendant 20") {UseShellExecute=false,CreateNoWindow=true}))
        {
            var handle=child.Handle;var birth=child.StartTime.ToUniversalTime().Ticks;
            Assert(child.WaitForExit(5000),"The owned stale-endpoint fixture has exited authoritatively.");
            Assert(!Native.ProcessAlive(child.Id,birth),"An exited retained process object is not a live broker.");
            File.WriteAllText(Path.Combine(stale,"command-broker.json"),new JavaScriptSerializer().Serialize(new BrokerEndpoint {Pid=child.Id,Birth=birth,Channel="CodexDock.Enrollment."+Guid.NewGuid().ToString("N")}));
            string error=null;
            try {CommandBrokerClient.Status(stale);}catch(IOException failure) {error=failure.Message;}
            Assert(error!=null && error.Contains("checkout connection is unavailable"),"A retained exited PID fails preflight explicitly rather than entering the pipe timeout.");
        }
        return checks;
    }
}
