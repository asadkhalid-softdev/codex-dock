using System;
using System.Diagnostics;
using System.Linq;
using CodexDock;

internal static class JobProbe
{
    private static int Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--child") { Console.In.ReadLine(); return 0; }
        if(args.Length>0 && args[0]=="--timed-child") { System.Threading.Thread.Sleep(1800); return 0; }
        if(args.Length>0 && args[0]=="--parent")
        {
            Console.In.ReadLine();
            using(var spawned=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--timed-child") {UseShellExecute=false,CreateNoWindow=true})) Console.WriteLine(spawned.Id);
            return 0;
        }
        var name="Local\\CodexDock.JobProbe."+Guid.NewGuid().ToString("N");
        var start=new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--child")
        {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true};
        using(var child=Process.Start(start))
        {
            try
            {
                using(var group=ProcessGroup.Create(name))
                {
                    group.Add(child);
                    var remote=group.KeepAliveIn(child);
                    using(var copied=ProcessGroup.CopyFromProcess(child.Id,child.StartTime.ToUniversalTime().Ticks,remote))
                        if(!copied.ProcessIds().Contains(child.Id)) throw new Exception("Copied process-group handle lost its member.");
                    bool rejected=false;
                    try {using(var wrong=ProcessGroup.CopyFromProcess(child.Id,child.StartTime.ToUniversalTime().Ticks+1,remote)) { }} catch(InvalidOperationException) {rejected=true;}
                    if(!rejected) throw new Exception("A changed holder identity was accepted.");
                    Console.WriteLine("Copied retained handle and rejected wrong creation identity: true");
                    if(!group.ProcessIds().Contains(child.Id)) throw new Exception("Assigned child absent from group.");
                    Console.WriteLine("Assigned child found: true");
                }
                Console.WriteLine("Child survived closing group handle: "+!child.HasExited);
                try
                {
                    using(var recovered=ProcessGroup.Open(name)) Console.WriteLine("Recovered group contains child: "+recovered.ProcessIds().Contains(child.Id));
                }
                catch(System.ComponentModel.Win32Exception error) { throw new Exception("Process-group recovery failed.",error); }
                TestOrphan();TestKeeperRecovery();return 0;
            }
            catch(Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { child.StandardInput.WriteLine(); child.StandardInput.Flush(); if(!child.WaitForExit(3000)) throw new Exception("Probe child did not exit."); }
        }
    }

    private static void TestOrphan()
    {
        var start=new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--parent")
        {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
        using(var parent=Process.Start(start))
        using(var group=ProcessGroup.Create("Local\\CodexDock.JobProbe."+Guid.NewGuid().ToString("N")))
        {
            group.Add(parent); group.KeepAliveIn(parent);
            parent.StandardInput.WriteLine(); parent.StandardInput.Flush();
            var childId=Int32.Parse(parent.StandardOutput.ReadLine());
            if(!parent.WaitForExit(3000)) throw new Exception("Probe parent did not exit.");
            if(!group.ProcessIds().Contains(childId)) throw new Exception("Orphaned grandchild was lost from tracking.");
            Console.WriteLine("Grandchild tracked after parent exit: true");
            using(var descendant=Process.GetProcessById(childId)) if(!descendant.WaitForExit(3000)) throw new Exception("Probe descendant did not exit.");
            var elapsed=Stopwatch.StartNew();
            while(group.ProcessIds().Count>0 && elapsed.ElapsedMilliseconds<3000) System.Threading.Thread.Sleep(20);
            if(group.ProcessIds().Count!=0) throw new Exception("Completed process group did not become empty.");
            Console.WriteLine("Process group empty after completion: true");
        }
    }

    private static void TestKeeperRecovery()
    {
        var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
        using(var keeper=Process.Start(new ProcessStartInfo(executable,"--child") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true}))
        using(var parent=Process.Start(new ProcessStartInfo(executable,"--parent") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true}))
        {
            try
            {
                var birth=keeper.StartTime.ToUniversalTime().Ticks;long retained;int descendant;
                using(var group=ProcessGroup.Create(null))
                {
                    group.Add(parent);retained=group.KeepAliveIn(keeper.Id,birth);
                    bool refused=false;
                    try {group.ReleaseRetainedHandleWhenEmpty(keeper.Id,birth,retained);} catch(InvalidOperationException) {refused=true;}
                    if(!refused) throw new Exception("Active tracking reference was released.");
                    parent.StandardInput.WriteLine();parent.StandardInput.Flush();
                    descendant=Int32.Parse(parent.StandardOutput.ReadLine());
                    if(!parent.WaitForExit(3000)) throw new Exception("Recovery fixture parent did not exit.");
                }
                using(var recovered=ProcessGroup.CopyFromProcess(keeper.Id,birth,retained))
                {
                    if(!recovered.ProcessIds().Contains(descendant)) throw new Exception("Keeper recovery lost the orphaned descendant.");
                    Console.WriteLine("Recovered through an independent holder after parent exit: true");
                    using(var process=Process.GetProcessById(descendant)) if(!process.WaitForExit(3000)) throw new Exception("Recovery fixture descendant did not exit.");
                    var wait=Stopwatch.StartNew();while(recovered.ProcessIds().Count>0 && wait.ElapsedMilliseconds<3000) System.Threading.Thread.Sleep(20);
                    if(recovered.ProcessIds().Count!=0) throw new Exception("Recovery fixture did not become empty.");
                    using(var different=ProcessGroup.Create(null))
                    {
                        bool rejected=false;
                        try {different.ReleaseRetainedHandleWhenEmpty(keeper.Id,birth,retained);} catch(InvalidOperationException) {rejected=true;}
                        if(!rejected) throw new Exception("A different job could close the retained reference.");
                    }
                    recovered.ReleaseRetainedHandleWhenEmpty(keeper.Id,birth,retained);
                    bool closed=false;
                    try {using(var stale=ProcessGroup.CopyFromProcess(keeper.Id,birth,retained)) { }} catch(System.ComponentModel.Win32Exception) {closed=true;}
                    if(!closed) throw new Exception("The completed group's retained handle was not closed.");
                    Console.WriteLine("Rejected active/wrong-object cleanup and released completed reference: true");
                }
            }
            finally {keeper.StandardInput.WriteLine();keeper.StandardInput.Flush();if(!keeper.WaitForExit(3000)) throw new Exception("Recovery keeper did not exit.");}
        }
    }
}
