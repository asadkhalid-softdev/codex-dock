using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class TaskObserverProbe
{
    private static string FixturePath(string value)
    {
        var path=Path.GetFullPath(value);
        Guid identifier;
        var filename=Path.GetFileName(path);
        if(!Path.GetDirectoryName(path).EndsWith(@"\CodexDock\feasibility\workspace-beta",StringComparison.OrdinalIgnoreCase) ||
            !filename.StartsWith("dock-enrollment-",StringComparison.Ordinal) || !filename.EndsWith(".json",StringComparison.Ordinal) ||
            !Guid.TryParseExact(filename.Substring(16,filename.Length-21),"N",out identifier))
            throw new IOException("Only the dedicated beta enrollment fixture is supported.");
        return path;
    }
    private static void Publish(string path,object value)
    {
        using(var stream=new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(stream)) {writer.Write(new JavaScriptSerializer().Serialize(value));writer.Flush();stream.Flush(true);}
        File.Move(path+".tmp",path);
    }
    private static int Recover(string path)
    {
        var saved=new JavaScriptSerializer().Deserialize<KeeperRecord>(File.ReadAllText(path+".keeper"));
        if(saved==null || saved.schema!=1 || saved.enrollment==null || saved.enrollment.schema!=1 || !saved.enrollment.enrolled)
            throw new IOException("The retained test identity is incomplete.");
        using(var group=ProcessGroup.CopyFromProcess(saved.holderPid,saved.holderStartedUtcTicks,saved.holderJobHandle))
        {
            var wait=Stopwatch.StartNew();int previous=-1,maximum=0;
            while(wait.ElapsedMilliseconds<30000)
            {
                var members=group.ProcessIds();maximum=Math.Max(maximum,members.Count);
                if(members.Contains(saved.holderPid)) throw new IOException("The profile holder must not be assigned to a command group.");
                if(members.Count!=previous) {Console.WriteLine("recoveredMembers="+members.Count);Console.Out.Flush();previous=members.Count;}
                if(members.Count==0)
                {
                    // This is development evidence, not the ownership ledger.
                    // Record completion before removing the recovery reference.
                    Publish(path+".completed",new {empty=true,maximumMembers=maximum,observedMs=wait.ElapsedMilliseconds});
                    group.ReleaseRetainedHandleWhenEmpty(saved.holderPid,saved.holderStartedUtcTicks,saved.holderJobHandle);
                    Console.WriteLine(new JavaScriptSerializer().Serialize(new {recovered=true,empty=true,retainedReferenceReleased=true,holderWasMember=false,maximumMembers=maximum}));
                    return 0;
                }
                Thread.Sleep(20);
            }
            throw new IOException("Recovery observation timed out; the reference was preserved.");
        }
    }
    private static bool HasEnded(EnrollmentRecord record)
    {
        try {using(var process=Process.GetProcessById(record.parentPid)) return process.HasExited || process.StartTime.ToUniversalTime().Ticks!=record.parentStartedUtcTicks;}
        catch(ArgumentException) {return true;}
    }
    private static int Main(string[] args)
    {
        try
        {
            var recover=args.Length==2 && args[1]=="--recover";
            var notificationMode=args.Length==2 && args[1]=="--notifications";
            var retain=args.Length==4 && args[1]=="--retain-in";
            if(args.Length!=1 && !recover && !retain && !notificationMode) throw new ArgumentException("Supply a fresh metadata path, optionally --retain-in PID creationTicks, --notifications, or --recover.");
            var path=FixturePath(args[0]);
            if(recover) return Recover(path);
            int holder=0;long holderBirth=0;
            if(retain)
            {
                holder=Int32.Parse(args[2]);holderBirth=Int64.Parse(args[3]);
                if(holder<=0 || holderBirth<=0 || File.Exists(path+".keeper") || File.Exists(path+".keeper.tmp"))
                    throw new IOException("A fresh fixture and exact live holder identity are required.");
            }
            Console.WriteLine("Waiting for the enrolled test task.");Console.Out.Flush();
            var wait=Stopwatch.StartNew();
            while(!File.Exists(path) && wait.ElapsedMilliseconds<90000) Thread.Sleep(100);
            if(!File.Exists(path)) throw new IOException("No enrollment metadata appeared.");
            var record=new JavaScriptSerializer().Deserialize<EnrollmentRecord>(File.ReadAllText(path));
            if(record==null || record.schema!=1 || !record.enrolled || !record.parentJobHandle.HasValue || Native.ProcessStartedUtcTicks(record.probePid)!=record.probeStartedUtcTicks)
                throw new IOException("Enrollment identity is incomplete or no longer live.");
            bool namedOpen=false;int? namedError=null;
            if(record.groupName!=null)
                try {using(var named=ProcessGroup.Open(record.groupName)) namedOpen=named.ProcessIds().Contains(record.parentPid);}
                catch(Win32Exception error) {namedError=error.NativeErrorCode;}
            using(var group=ProcessGroup.CopyFromProcess(record.parentPid,record.parentStartedUtcTicks,record.parentJobHandle.Value))
            using(var notifications=notificationMode ? new JobCompletionPort() : null)
            {
                var members=group.ProcessIds();
                if(!members.Contains(record.parentPid) || !members.Contains(record.probePid)) throw new IOException("The job does not contain its declared live shell and probe.");
                if(notifications!=null) group.AssociateNotifications(notifications,1);
                Console.WriteLine(new JavaScriptSerializer().Serialize(new {copied=true,namedOpen=namedOpen,namedError=namedError,initialMembers=members.Count}));Console.Out.Flush();
                if(retain)
                {
                    if(members.Contains(holder)) throw new IOException("The profile holder must not be part of the task group.");
                    var remote=group.KeepAliveIn(holder,holderBirth);
                    // Keep the durable descriptor even if acknowledgment fails.
                    // A later --recover can reconcile and release this reference.
                    var kept=new KeeperRecord {schema=1,holderPid=holder,holderStartedUtcTicks=holderBirth,holderJobHandle=remote,enrollment=record};
                    Console.WriteLine(new JavaScriptSerializer().Serialize(kept));Console.Out.Flush();
                    Publish(path+".keeper",kept);
                }
                using(var ack=new FileStream(path+".ack",FileMode.CreateNew,FileAccess.Write,FileShare.Read)) {ack.WriteByte(1);ack.Flush(true);}
                if(retain) {Console.WriteLine("Observer exiting; recovery reference retained in the verified holder.");return 0;}
                var run=Stopwatch.StartNew();bool parentExited=false,orphanObserved=false,emptyHint=false;int maximum=members.Count,previous=-1,notificationCount=0;
                while(run.ElapsedMilliseconds<30000)
                {
                    members=group.ProcessIds();maximum=Math.Max(maximum,members.Count);
                    parentExited=HasEnded(record);
                    if(parentExited && members.Any(id=>id!=record.parentPid && id!=record.probePid)) orphanObserved=true;
                    if(members.Count!=previous) {Console.WriteLine("members="+members.Count+" parentExited="+parentExited);Console.Out.Flush();previous=members.Count;}
                    if(members.Count==0)
                    {
                        Console.WriteLine(new JavaScriptSerializer().Serialize(new {empty=true,parentExited=parentExited,orphanObserved=orphanObserved,maximumMembers=maximum,observedMs=run.ElapsedMilliseconds,notifications=notificationCount,emptyHintSeen=emptyHint}));return 0;
                    }
                    if(notifications!=null)
                    {
                        var note=notifications.Wait(500);
                        if(note!=null) {notificationCount++;emptyHint|=note.EmptyHint;}
                    }
                    else Thread.Sleep(20);
                }
                throw new IOException("The tracked group did not become empty during the bounded observation.");
            }
        }
        catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
}
