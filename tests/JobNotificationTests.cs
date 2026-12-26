using System;
using System.Diagnostics;
using CodexDock;

internal static class JobNotificationTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static Process Child()
    {return Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--monitor-child") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true});}
    private static void Stop(Process child)
    {if(!child.HasExited) {child.StandardInput.WriteLine();child.StandardInput.Flush();if(!child.WaitForExit(3000)) throw new Exception("Notification fixture did not stop.");}}
    private static JobNotification Find(JobCompletionPort port,ulong key,uint message)
    {
        var wait=Stopwatch.StartNew();
        while(wait.ElapsedMilliseconds<3000)
        {
            var value=port.Wait(100);
            if(value!=null && value.Key==key && value.Message==message) return value;
        }
        throw new Exception("Expected native task notification did not arrive.");
    }
    public static int Run()
    {
        checks=0;
        using(var first=Child())
        using(var second=Child())
        using(var firstGroup=ProcessGroup.Create(null))
        using(var secondGroup=ProcessGroup.Create(null))
        {
            try
            {
                firstGroup.Add(first);secondGroup.Add(second);
                using(var port=new JobCompletionPort())
                {
                    Assert(port.Wait(0)==null,"An empty notification queue times out without an idle claim");
                    port.Wake();Assert(port.Wait(1000).Wake,"A private wake packet can stop the monitor without closing a task job");
                    firstGroup.AssociateNotifications(port,11);secondGroup.AssociateNotifications(port,22);
                    // The initial association reports existing live members.
                    var firstSeen=false;var secondSeen=false;var wait=Stopwatch.StartNew();
                    while((!firstSeen || !secondSeen) && wait.ElapsedMilliseconds<3000)
                    {
                        var value=port.Wait(100);if(value==null || value.Message!=6) continue;
                        if(value.Key==11 && value.ProcessId==first.Id) firstSeen=true;
                        if(value.Key==22 && value.ProcessId==second.Id) secondSeen=true;
                    }
                    Assert(firstSeen && secondSeen,"One notification queue routes existing members from two jobs by key");
                    Stop(first);
                    Assert(Find(port,11,4).EmptyHint,"Completed job emits a keyed empty hint");
                    Assert(firstGroup.ProcessIds().Count==0 && secondGroup.ProcessIds().Contains(second.Id),"An empty hint for one job does not declare another job idle");
                }
                Assert(!second.HasExited,"Closing a notification queue leaves the active command alive");
                using(var replacement=new JobCompletionPort())
                {
                    secondGroup.AssociateNotifications(replacement,33);
                    Assert(Find(replacement,33,6).ProcessId==second.Id,"A fresh monitor replaces the dead queue and observes the surviving member");
                    Stop(second);
                    Assert(Find(replacement,33,4).EmptyHint && secondGroup.ProcessIds().Count==0,"Recovered notifications still require a matching kernel-empty query");
                }
            }
            finally {Stop(first);Stop(second);}
        }
        return checks;
    }
}
