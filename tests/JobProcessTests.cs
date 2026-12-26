using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class JobProcessTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    public static int Fixture(string[] args)
    {
        using(var own=Process.GetCurrentProcess())
        using(var child=Process.Start(new ProcessStartInfo(own.MainModule.FileName,"--enrollment-descendant 3000") {UseShellExecute=false,CreateNoWindow=true}))
        {
            File.WriteAllText(Path.Combine(args[1],"started.tmp"),new JavaScriptSerializer().Serialize(new {
                pid=own.Id,birth=own.StartTime.ToUniversalTime().Ticks,childPid=child.Id,childBirth=child.StartTime.ToUniversalTime().Ticks,
                argument=args[2],environment=Environment.GetEnvironmentVariable("CODEX_DOCK_CREATION_TEST"),cwd=Environment.CurrentDirectory}));
            // Publish only after the writer closes its handle.
            File.Move(Path.Combine(args[1],"started.tmp"),Path.Combine(args[1],"started.json"));
            Thread.Sleep(300);return 0;
        }
    }
    public static int Run(string root)
    {
        checks=0;
        var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
        var directory=Path.Combine(root,"creation-time é workspace");Directory.CreateDirectory(directory);
        var payload="Native é🙂 quote \" and trailing slash\\";
        var environment="Private fixture value é🙂";
        var start=new ProcessStartInfo(executable,"--creation-fixture "+DesktopRuntime.Quote(directory)+" "+DesktopRuntime.Quote(payload))
            {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory};
        start.EnvironmentVariables["CODEX_DOCK_CREATION_TEST"]=environment;
        var groupName="Local\\CodexDock.CreationTest."+Guid.NewGuid().ToString("N");
        var group=ProcessGroup.Create(groupName);
        Process child=null;
        try
        {
            using(var parent=JobProcess.Start(start,group))
            {
                Assert(group.ProcessIds().Contains(parent.Id),"The initial process is already in its group when tracked launch returns");
                var path=Path.Combine(directory,"started.json");var clock=Stopwatch.StartNew();
                while(!File.Exists(path) && clock.ElapsedMilliseconds<2500) Thread.Sleep(10);
                var metadata=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
                Assert((int)metadata["pid"]==parent.Id && Convert.ToInt64(metadata["birth"])==parent.StartTime.ToUniversalTime().Ticks,"The process that ran matches the creation-time identity");
                Assert((string)metadata["argument"]==payload,"Unicode, quotes, and a trailing backslash survive native launch");
                Assert((string)metadata["environment"]==environment && (string)metadata["cwd"]==directory,"The exact explicit environment and working directory reach the native process");
                child=Process.GetProcessById((int)metadata["childPid"]);
                var pinnedChild=child.Handle;
                Assert(child.StartTime.ToUniversalTime().Ticks==Convert.ToInt64(metadata["childBirth"]) && group.ProcessIds().Contains(child.Id),"An immediate descendant inherits creation-time tracking");
                Assert(parent.WaitForExit(2500) && parent.ExitCode==0 && group.ProcessIds().Contains(child.Id),"Descendant membership survives the initial process exiting");
                var childBirth=child.StartTime.ToUniversalTime().Ticks;
                var retained=group.KeepAliveIn(child.Id,childBirth);
                group.VerifyRetainedHandle(child.Id,childBirth,retained);
                Assert(true,"Recovery verifies that the retained reference is the same native job object");
                Throws(()=>group.VerifyRetainedHandle(child.Id,childBirth+1,retained),"Recovery rejects a stale holder creation time");
                using(var different=ProcessGroup.Create("Local\\CodexDock.CreationTest."+Guid.NewGuid().ToString("N")))
                {
                    var otherReference=different.KeepAliveIn(child.Id,childBirth);
                    Throws(()=>group.VerifyRetainedHandle(child.Id,childBirth,otherReference),"Recovery rejects a reused handle value pointing at another native job");
                    different.VerifyRetainedHandle(child.Id,childBirth,otherReference);
                    Assert(true,"A rejected recovery read leaves the other native tracking reference intact");
                }
                group.Dispose();
                Assert(!child.HasExited,"Closing the passive group handle does not kill its live descendant");
                using(var reopened=ProcessGroup.Open(groupName))
                {
                    reopened.VerifyRetainedHandle(child.Id,childBirth,retained);
                    Assert(reopened.ProcessIds().Contains(child.Id),"Recovery after observer closure matches the retained reference and surviving descendant");
                }
                Assert(child.WaitForExit(4500) && child.ExitCode==0,"The controlled descendant finishes normally");
            }
        }
        finally {group.Dispose();if(child!=null) {try {child.WaitForExit(4500);}finally {child.Dispose();}}}
        using(var invalidGroup=ProcessGroup.Create("Local\\CodexDock.CreationTest."+Guid.NewGuid().ToString("N")))
        {
            Throws(()=>JobProcess.Start(new ProcessStartInfo("relative.exe") {UseShellExecute=false},invalidGroup),"An unqualified executable path cannot start");
            Throws(()=>JobProcess.Start(new ProcessStartInfo(executable) {UseShellExecute=true},invalidGroup),"Shell-based launch cannot bypass creation-time tracking");
            Throws(()=>JobProcess.Start(new ProcessStartInfo(executable) {UseShellExecute=false,RedirectStandardInput=true},invalidGroup),"Unsupported stream redirection is rejected before creating a process");
            Assert(invalidGroup.ProcessIds().Count==0,"Rejected launch choices create no untracked fallback process");
        }
        return checks;
    }
}
