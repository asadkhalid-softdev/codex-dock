using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class EnrollmentRequest
    {
        public string Ticket {get;set;}
        public int HelperPid {get;set;}
        public long HelperBirth {get;set;}
        public int ShellPid {get;set;}
        public long ShellBirth {get;set;}
        public long ShellHandle {get;set;}
    }
    internal sealed class EnrollmentReply
    {
        public string Ticket {get;set;}
        public int BrokerPid {get;set;}
        public long BrokerBirth {get;set;}
        public long Mapping {get;set;}
        public int Length {get;set;}
        public string Digest {get;set;}
    }
    // Files carry only process/handle metadata. Source stays in an anonymous
    // read-only mapping, shared with the verified helper after durable tracking.
    // One fresh directory per reservation prevents replies crossing commands.
    internal static class EnrollmentExchange
    {
        public static string DirectoryFor(string cwd,string ticket)
        {
            Guid id;if(!Guid.TryParseExact(ticket,"N",out id)) throw new ArgumentException("Invalid command reservation.");
            return Path.Combine(Native.CanonicalDirectory(cwd),".codex-dock-enrollment-"+ticket);
        }
        public static string RequireDirectory(string path,string ticket)
        {
            var full=Path.GetFullPath(path).TrimEnd('\\');
            var expected=DirectoryFor(Path.GetDirectoryName(full),ticket);
            if(!String.Equals(full,expected,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Native.CanonicalDirectory(full),full+"\\",StringComparison.OrdinalIgnoreCase))
                throw new IOException("The enrollment directory identity changed.");
            return full;
        }
        public static void Publish(string folder,string ticket,string name,object value)
        {
            folder=RequireDirectory(folder,ticket);
            var target=Path.Combine(folder,name);var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false)))
                {writer.Write(new JavaScriptSerializer().Serialize(value));writer.Flush();stream.Flush(true);}
                RequireDirectory(folder,ticket);File.Move(temp,target);
            }
            finally {if(File.Exists(temp)) File.Delete(temp);}
        }
        public static T Read<T>(string folder,string ticket,string name)
        {
            folder=RequireDirectory(folder,ticket);
            if((File.GetAttributes(Path.Combine(folder,name))&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Enrollment metadata cannot be a symbolic link.");
            using(var stream=new FileStream(Path.Combine(folder,name),FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(stream.Length>4096) throw new IOException("Enrollment metadata is too large.");
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true),false))
                {
                    var value=new JavaScriptSerializer().Deserialize<T>(reader.ReadToEnd());
                    if(value==null) throw new IOException("Enrollment metadata is missing.");
                    return value;
                }
            }
        }
        public static void CleanupCompleted(string cwd,string ticket)
        {
            var folder=DirectoryFor(cwd,ticket);
            if(!Directory.Exists(folder)) return;
            RequireDirectory(folder,ticket);
            // Never recurse into a workspace or remove unknown files. A
            // partially published temp file remains available for diagnosis.
            foreach(var name in new[]{"request.json","reply.json","cancelled.json"}) File.Delete(Path.Combine(folder,name));
            if(Directory.GetFileSystemEntries(folder).Length==0) Directory.Delete(folder,false);
        }
    }

    internal sealed class CommandEnrollment : IDisposable
    {
        private readonly OwnershipCoordinator coordinator;
        private readonly CommandTask task;
        private readonly SharedCommandBuffer source;
        public readonly string Folder;
        private bool disposed;
        private bool enrollmentAttempted;
        public CommandEnrollment(OwnershipCoordinator coordinator,CommandTask task,string command)
        {
            if(task==null || task.State!="pending" || SharedCommandBuffer.Hash(command)!=task.CommandDigest)
                throw new ArgumentException("The command does not match its pending reservation.");
            this.coordinator=coordinator;this.task=task;
            Folder=EnrollmentExchange.DirectoryFor(task.WorkingDirectory,task.Id);
            if(Directory.Exists(Folder)) throw new IOException("This reservation already has an enrollment exchange. Reconcile it before retrying.");
            source=new SharedCommandBuffer(task.Id,command);
            try {Directory.CreateDirectory(Folder);EnrollmentExchange.RequireDirectory(Folder,task.Id);}
            catch {source.Dispose();throw;}
        }
        public bool TryAccept(string helperExecutable,int holderPid,long holderBirth)
        {
            if(disposed) throw new ObjectDisposedException("CommandEnrollment");
            if(enrollmentAttempted) throw new InvalidOperationException("This reservation already attempted durable enrollment. Reconcile it before retrying.");
            if(!File.Exists(Path.Combine(Folder,"request.json"))) return false;
            var request=EnrollmentExchange.Read<EnrollmentRequest>(Folder,task.Id,"request.json");
            if(request.Ticket!=task.Id || request.ShellHandle<=0) throw new IOException("The shell reservation does not match.");
            ProcessIdentity.VerifyHelper(request.HelperPid,request.HelperBirth,request.ShellPid,request.ShellBirth,helperExecutable);
            using(var group=ProcessGroup.CopyFromProcess(request.ShellPid,request.ShellBirth,request.ShellHandle))
            {
                var members=group.ProcessIds();
                if(!members.Contains(request.ShellPid) || !members.Contains(request.HelperPid) || members.Contains(holderPid))
                    throw new IOException("The enrollment group does not contain its live helper and shell, or contains the profile holder.");
                var reference=new TaskJobReference {HolderPid=holderPid,HolderStartedUtcTicks=holderBirth,
                    Handle=group.KeepAliveIn(holderPid,holderBirth),ShellPid=request.ShellPid,ShellStartedUtcTicks=request.ShellBirth};
                enrollmentAttempted=true;
                // A failed persistence leaves the reservation pending and no
                // payload is released. Retained handles never terminate work.
                coordinator.RecordCommandTracking(task.Id,reference);
                var mapping=source.ShareWith(request.HelperPid,request.HelperBirth);
                using(var own=Process.GetCurrentProcess())
                    EnrollmentExchange.Publish(Folder,task.Id,"reply.json",new EnrollmentReply {Ticket=task.Id,BrokerPid=own.Id,
                        BrokerBirth=own.StartTime.ToUniversalTime().Ticks,Mapping=mapping,Length=source.ByteLength,Digest=source.Digest});
            }
            return true;
        }
        public void Dispose() {if(disposed) return;disposed=true;source.Dispose();}
    }

    internal static class CommandEnrollmentHelper
    {
        public static string Receive(string folder,string ticket,int brokerPid,long brokerBirth,string expectedDigest,int timeout)
        {
            if(timeout<1 || timeout>30000 || brokerPid<=0 || brokerBirth<=0 || expectedDigest==null || expectedDigest.Length!=64) throw new ArgumentException("Invalid enrollment deadline, broker identity, or command digest.");
            folder=EnrollmentExchange.RequireDirectory(folder,ticket);
            if(File.Exists(Path.Combine(folder,"cancelled.json"))) throw new IOException("This command reservation was revoked before dispatch. Retry with a new command invocation.");
            using(var own=Process.GetCurrentProcess())
            using(var parent=Process.GetProcessById(ProcessIdentity.Parent(own.Id,own.StartTime.ToUniversalTime().Ticks)))
            using(var group=ProcessGroup.Create(null))
            {
                if(parent.ProcessName!="powershell" && parent.ProcessName!="pwsh") throw new IOException("Command enrollment requires the invoking PowerShell process.");
                var parentBirth=parent.StartTime.ToUniversalTime().Ticks;
                group.Add(parent);group.Add(own);
                var handle=group.KeepAliveIn(parent);
                EnrollmentExchange.Publish(folder,ticket,"request.json",new EnrollmentRequest {Ticket=ticket,HelperPid=own.Id,
                    HelperBirth=own.StartTime.ToUniversalTime().Ticks,ShellPid=parent.Id,ShellBirth=parentBirth,ShellHandle=handle});
                var watch=Stopwatch.StartNew();
                while(!File.Exists(Path.Combine(folder,"reply.json")))
                {
                    if(File.Exists(Path.Combine(folder,"cancelled.json"))) throw new IOException("This command reservation was revoked before dispatch. Retry with a new command invocation.");
                    if(watch.ElapsedMilliseconds>=timeout) throw new TimeoutException("Codex Dock did not acknowledge command tracking. The command was not dispatched.");
                    // An AppContainer may be unable to query the outside broker.
                    // Missing observation is uncertainty, not proof it stopped.
                    var observedBirth=Native.ProcessStartedUtcTicks(brokerPid);
                    if(observedBirth>0 && observedBirth!=brokerBirth) throw new IOException("The enrollment broker identity changed. The command was not dispatched.");
                    Thread.Sleep(20);
                }
                var reply=EnrollmentExchange.Read<EnrollmentReply>(folder,ticket,"reply.json");
                if(reply.Ticket!=ticket || reply.BrokerPid!=brokerPid || reply.BrokerBirth!=brokerBirth || reply.Digest!=expectedDigest)
                    throw new IOException("The enrolled command reply does not match this reservation.");
                var command=SharedCommandBuffer.ReadOwned(reply.Mapping,reply.Length,ticket,expectedDigest);
                if(!group.ProcessIds().Contains(parent.Id) || Native.ProcessStartedUtcTicks(parent.Id)!=parentBirth)
                    throw new IOException("The enrolled shell identity changed.");
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(command));
            }
        }
    }
}
