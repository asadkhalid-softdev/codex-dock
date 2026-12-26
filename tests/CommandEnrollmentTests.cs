using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using CodexDock;

internal static class CommandEnrollmentTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static Process Start(string script,string folder)
    {
        var shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
        return Process.Start(new ProcessStartInfo(shell,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))
            {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,RedirectStandardOutput=true,RedirectStandardError=true});
    }
    private static string Wrap(CommandEnrollment enrollment,CommandTask ticket,int milliseconds)
    {
        using(var own=Process.GetCurrentProcess())
            return CommandEnvelope.PowerShell(Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),"DockEnroll.exe"),ticket.Id,
                "--enroll",enrollment.Folder,ticket.Id,own.Id.ToString(),own.StartTime.ToUniversalTime().Ticks.ToString(),ticket.CommandDigest,milliseconds.ToString());
    }
    private static void WaitFor(Func<bool> predicate,string reason)
    {
        var watch=Stopwatch.StartNew();while(!predicate()) {if(watch.ElapsedMilliseconds>=10000) throw new Exception(reason);Thread.Sleep(20);}
    }
    public static int Run(string root)
    {
        checks=0;
        var folder=Path.Combine(root,"enrollment-workspace");Directory.CreateDirectory(folder);
        var state=Path.Combine(root,"enrollment-state");var coordinator=new OwnershipCoordinator(state);
        var marker=Path.Combine(folder,"body-ran");
        var binary=System.Reflection.Assembly.GetExecutingAssembly().Location.Replace("'","''");
        var source="[IO.File]::WriteAllText('"+marker.Replace("'","''")+"','yes'); Write-Output 'enrolled ä雪'; Start-Sleep -Milliseconds 1000; "+
            "$child=[Diagnostics.Process]::Start([Diagnostics.ProcessStartInfo]@{FileName='"+binary+"';Arguments='--enrollment-descendant 4500';UseShellExecute=$false;CreateNoWindow=$true}); Write-Output $child.Id";
        var ticket=coordinator.ReserveCommand("alpha",folder,"session","turn","tool",source);
        var helper=Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),"DockEnroll.exe");
        using(var own=Process.GetCurrentProcess())
        using(var enrollment=new CommandEnrollment(coordinator,ticket,source))
        using(var shell=Start(Wrap(enrollment,ticket,15000),folder))
        {
            var output=shell.StandardOutput.ReadToEndAsync();var errors=shell.StandardError.ReadToEndAsync();
            try
            {
                WaitFor(()=>File.Exists(Path.Combine(enrollment.Folder,"request.json")),"Shell did not request enrollment.");
                Assert(!File.Exists(marker) && !shell.HasExited,"The source body is held until the host durably enrolls its shell");
                var request=EnrollmentExchange.Read<EnrollmentRequest>(enrollment.Folder,ticket.Id,"request.json");
                Throws(()=>ProcessIdentity.VerifyHelper(request.HelperPid,request.HelperBirth,own.Id,own.StartTime.ToUniversalTime().Ticks,helper),"A helper cannot enroll a different parent process");
                Throws(()=>enrollment.TryAccept(helper,own.Id,own.StartTime.ToUniversalTime().Ticks+1),"A changed broker holder identity prevents payload dispatch");
                Assert(!File.Exists(marker) && coordinator.Read().CommandTasks.Single().State=="pending","Failed enrollment preserves a pending barrier and does not dispatch source");
                Assert(enrollment.TryAccept(helper,own.Id,own.StartTime.ToUniversalTime().Ticks),"A verified helper binds a durable command tracking reference");
                WaitFor(()=>File.Exists(marker),"Enrolled source was not dispatched.");
                Assert(coordinator.Read().CommandTasks.Single().State=="tracking","Source runs only after tracking is persisted");
                Assert(Directory.GetFiles(enrollment.Folder).All(p=>!File.ReadAllText(p).Contains(source)),"Enrollment metadata never stores command source");
                Throws(()=>enrollment.TryAccept(helper,own.Id,own.StartTime.ToUniversalTime().Ticks),"Enrollment cannot release the same command a second time");
                coordinator.AfterTool("alpha","session","turn","tool");coordinator.EndTurn("alpha","session","turn",false);
                coordinator.RequestHandoff(folder,"alpha","beta");
                using(var monitor=new CommandTaskMonitor(new OwnershipCoordinator(state)))
                {
                    monitor.Reconcile();
                    Throws(()=>coordinator.CompleteHandoff(folder,"beta",()=>true),"An enrolled active shell blocks handoff after its lifecycle hooks have finished");
                }
                Assert(!shell.HasExited,"Closing a monitor leaves command work running");
                using(var recovered=new CommandTaskMonitor(new OwnershipCoordinator(state)))
                {
                    recovered.Reconcile();
                    if(!shell.WaitForExit(10000)) throw new Exception("Enrolled shell did not exit.");
                    recovered.Reconcile();
                    Assert(coordinator.Read().CommandTasks.Single().State=="tracking","An orphaned descendant keeps the command active after its PowerShell parent exits");
                    Throws(()=>coordinator.CompleteHandoff(folder,"beta",()=>true),"An enrolled descendant blocks handoff after its shell has exited");
                    Assert(shell.ExitCode==0 && output.GetAwaiter().GetResult().Contains("enrolled"),"The enrolled command completes with its normal output and exit status: "+errors.GetAwaiter().GetResult());
                    WaitFor(()=>{recovered.Reconcile();return coordinator.Read().CommandTasks.Single().State=="released";},"Recovered monitor did not persist completion and clean up its handle.");
                    Assert(coordinator.Read().CommandTasks.Single().ProvedEmpty,"A restarted monitor recovers the retained job and persists kernel-empty proof");
                    Assert(!Directory.Exists(enrollment.Folder),"Completed exchange metadata is removed after kernel-empty proof");
                }
                coordinator.CompleteHandoff(folder,"beta",()=>true);
                Assert(coordinator.Read().Leases.Single().Owner=="beta","Verified completion permits explicit checkout handoff");
            }
            finally {if(!shell.HasExited) {shell.Kill();shell.WaitForExit(3000);}}
        }
        var failed=coordinator.ReserveCommand("beta",folder,"failed","turn","tool","Write-Output 'UNACKNOWLEDGED-BODY'");
        using(var enrollment=new CommandEnrollment(coordinator,failed,"Write-Output 'UNACKNOWLEDGED-BODY'"))
        using(var shell=Start(Wrap(enrollment,failed,300),folder))
        {
            var output=shell.StandardOutput.ReadToEndAsync();var errors=shell.StandardError.ReadToEndAsync();
            if(!shell.WaitForExit(10000)) {shell.Kill();throw new Exception("Unacknowledged shell did not time out.");}
            Assert(shell.ExitCode!=0 && !output.GetAwaiter().GetResult().Contains("UNACKNOWLEDGED-BODY"),"Broker timeout exits without dispatching the unacknowledged body: "+errors.GetAwaiter().GetResult());
            using(var monitor=new CommandTaskMonitor(coordinator))
                Assert(monitor.Reconcile().ContainsKey(failed.Id) && coordinator.Read().CommandTasks.Last().State=="pending","Missing acknowledgment remains an explicit recovery barrier");
        }
        return checks;
    }
}
