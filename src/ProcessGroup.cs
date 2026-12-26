using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    internal sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private JobHandle() : base(true) { }
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        protected override bool ReleaseHandle() { return CloseHandle(handle); }
    }

    internal sealed class ProcessGroup : IDisposable
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern JobHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern JobHandle OpenJobObject(uint access,bool inherit,string name);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool AssignProcessToJobObject(JobHandle job,IntPtr process);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool IsProcessInJob(IntPtr process,JobHandle job,out bool belongs);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool QueryInformationJobObject(JobHandle job,int info,IntPtr buffer,uint length,out uint returned);
        [StructLayout(LayoutKind.Sequential)] private struct CompletionAssociation {public UIntPtr Key;public IntPtr Port;}
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool SetInformationJobObject(JobHandle job,int info,ref CompletionAssociation value,uint length);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool DuplicateHandle(IntPtr sourceProcess,JobHandle source,IntPtr targetProcess,out IntPtr target,uint access,bool inherit,uint options);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetProcessTimes(SafeProcessHandle process,out long created,out long exited,out long kernel,out long user);
        [DllImport("kernel32.dll",SetLastError=true,EntryPoint="DuplicateHandle")] private static extern bool DuplicateRemoteHandle(SafeProcessHandle sourceProcess,IntPtr source,IntPtr targetProcess,out JobHandle target,uint access,bool inherit,uint options);
        [DllImport("Kernelbase.dll",SetLastError=true)] private static extern bool CompareObjectHandles(JobHandle first,JobHandle second);
        private readonly JobHandle handle;
        public readonly bool NewlyCreated;
        public readonly string Name;
        private int nativeLaunches,existingAssignment;
        internal int NativeLaunches {get {return Interlocked.CompareExchange(ref nativeLaunches,0,0);}}
        internal bool ExistingAssignmentUsed {get {return Interlocked.CompareExchange(ref existingAssignment,0,0)!=0;}}
        internal int NoteNativeLaunch() {return Interlocked.Increment(ref nativeLaunches);}
        private ProcessGroup(JobHandle handle,bool created,string name=null) { this.handle=handle; NewlyCreated=created;Name=name; }
        public static ProcessGroup Create(string name)
        {
            var handle = CreateJobObject(IntPtr.Zero,name);
            var status=Marshal.GetLastWin32Error();
            if(handle.IsInvalid) { var error=Marshal.GetLastWin32Error(); handle.Dispose(); throw new Win32Exception(error,"Cannot create the task process group."); }
            return new ProcessGroup(handle,status!=183,name);
        }
        public static ProcessGroup Open(string name)
        {
            var handle = OpenJobObject(0x0004|0x0001,false,name);
            if(handle.IsInvalid) { var error=Marshal.GetLastWin32Error(); handle.Dispose(); throw new Win32Exception(error,"Cannot recover the task process group."); }
            return new ProcessGroup(handle,false,name);
        }
        public static ProcessGroup CopyFromProcess(int pid,long expectedStartedUtcTicks,long remoteHandle)
        {
            if(pid<=0 || expectedStartedUtcTicks<=0 || remoteHandle<=0) throw new ArgumentException("Incomplete process-group recovery identity.");
            // Hold one process handle across identity verification and duplication;
            // a reused PID must not redirect a saved handle value to another process.
            using(var source=OpenVerifiedHolder(pid,expectedStartedUtcTicks))
            {
                JobHandle copied;
                if(!DuplicateRemoteHandle(source,new IntPtr(remoteHandle),GetCurrentProcess(),out copied,0,false,2))
                {var error=Marshal.GetLastWin32Error();if(copied!=null) copied.Dispose();throw new Win32Exception(error,"Cannot recover the retained task handle.");}
                var group=new ProcessGroup(copied,false);
                try {group.ProcessIds();return group;} catch {group.Dispose();throw;}
            }
        }
        internal static SafeProcessHandle OpenVerifiedHolder(int pid,long expectedStartedUtcTicks)
        {
            if(pid<=0 || expectedStartedUtcTicks<=0) throw new ArgumentException("Incomplete tracking-handle holder identity.");
            var source=OpenProcess(0x1000|0x0040,false,pid);
            try
            {
                if(source.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot open the tracking-handle holder.");
                long created,exited,kernel,user;
                if(!GetProcessTimes(source,out created,out exited,out kernel,out user)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if(exited!=0 || DateTime.FromFileTimeUtc(created).Ticks!=expectedStartedUtcTicks) throw new InvalidOperationException("The tracking-handle holder exited or changed. Ownership remains unchanged.");
                return source;
            }
            catch {source.Dispose();throw;}
        }
        internal static SafeProcessHandle OpenMemberIdentity(int pid,out long birth)
        {
            birth=0;var process=OpenProcess(0x1000,false,pid);
            try
            {
                if(process.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot identify a native group member.");
                long created,exited,kernel,user;
                if(!GetProcessTimes(process,out created,out exited,out kernel,out user) || exited!=0) throw new IOException("A native group member exited while it was being identified.");
                birth=DateTime.FromFileTimeUtc(created).Ticks;return process;
            }
            catch {process.Dispose();throw;}
        }
        public long KeepAliveIn(int pid,long expectedStartedUtcTicks)
        {
            using(var target=OpenVerifiedHolder(pid,expectedStartedUtcTicks))
            {
                IntPtr remote;
                if(!DuplicateHandle(GetCurrentProcess(),handle,target.DangerousGetHandle(),out remote,0,false,2))
                    throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot retain task tracking in the profile process.");
                return remote.ToInt64();
            }
        }
        public void ReleaseRetainedHandleWhenEmpty(int pid,long expectedStartedUtcTicks,long remoteHandle)
        {
            if(remoteHandle<=0) throw new ArgumentException("Missing retained handle.");
            if(ProcessIds().Count!=0) throw new InvalidOperationException("The task group is still active; its recovery reference is preserved.");
            using(var source=OpenVerifiedHolder(pid,expectedStartedUtcTicks))
            {
                JobHandle copied;
                if(!DuplicateRemoteHandle(source,new IntPtr(remoteHandle),GetCurrentProcess(),out copied,0,false,2))
                {var error=Marshal.GetLastWin32Error();if(copied!=null) copied.Dispose();throw new Win32Exception(error,"Cannot verify the retained tracking reference.");}
                using(copied)
                    if(!CompareObjectHandles(handle,copied)) throw new InvalidOperationException("The retained handle is a different object; it was left intact.");
                JobHandle removed;
                if(!DuplicateRemoteHandle(source,new IntPtr(remoteHandle),GetCurrentProcess(),out removed,0,false,1|2))
                {var error=Marshal.GetLastWin32Error();if(removed!=null) removed.Dispose();throw new Win32Exception(error,"Retained handle cleanup failed; reconciliation is required.");}
                if(removed!=null) removed.Dispose();
            }
        }
        public void Add(Process process)
        {
            bool belongs;
            if(!IsProcessInJob(process.Handle,handle,out belongs)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if(!belongs)
            {
                Interlocked.Exchange(ref existingAssignment,1);
                if(!AssignProcessToJobObject(handle,process.Handle)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot track this process and its future children.");
            }
        }
        public long KeepAliveIn(Process process)
        {
            // The otherwise idle handle belongs to the tracked process and is
            // closed by Windows when it exits. No code is run in that process.
            // This preserves the named group through a Dock crash without an
            // extra resident guardian process or a kill-on-close policy.
            IntPtr remote;
            if(!DuplicateHandle(GetCurrentProcess(),handle,process.Handle,out remote,0,false,2))
                throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot preserve task tracking through a Dock restart.");
            return remote.ToInt64();
        }
        public void VerifyRetainedHandle(int pid,long expectedStartedUtcTicks,long remoteHandle)
        {
            if(remoteHandle<=0) throw new ArgumentException("Missing retained tracking reference.");
            using(var source=OpenVerifiedHolder(pid,expectedStartedUtcTicks))
            {
                JobHandle copied;
                // Duplicate for comparison only. The remote handle is never
                // closed or changed by a recovery/inspection read.
                if(!DuplicateRemoteHandle(source,new IntPtr(remoteHandle),GetCurrentProcess(),out copied,0,false,2))
                {var error=Marshal.GetLastWin32Error();if(copied!=null) copied.Dispose();throw new Win32Exception(error,"Cannot verify the retained tracking reference.");}
                using(copied)
                    if(!CompareObjectHandles(handle,copied)) throw new InvalidOperationException("The retained handle is a different object; it was left intact.");
            }
        }
        public List<int> ProcessIds()
        {
            var size=4096;
            while(size<=1024*1024)
            {
                var buffer=Marshal.AllocHGlobal(size);
                try
                {
                    uint returned;
                    if(QueryInformationJobObject(handle,3,buffer,(uint)size,out returned))
                    {
                        var count=Marshal.ReadInt32(buffer,4);
                        if(count<0 || count>(size-8)/IntPtr.Size) throw new InvalidOperationException("Invalid process group snapshot.");
                        var result=new List<int>();
                        for(var i=0;i<count;i++) result.Add(checked((int)Marshal.ReadIntPtr(buffer,8+i*IntPtr.Size).ToInt64()));
                        return result;
                    }
                    var error=Marshal.GetLastWin32Error();
                    if(error!=234) throw new Win32Exception(error,"Cannot establish task process activity.");
                }
                finally { Marshal.FreeHGlobal(buffer); }
                size*=2;
            }
            throw new InvalidOperationException("Task process activity exceeds the supported snapshot size.");
        }
        public void AssociateNotifications(JobCompletionPort port,ulong key)
        {
            if(port==null || key==0) throw new ArgumentException("A notification queue and nonzero task key are required.");
            // Windows 8+ allows removing a dead monitor's association. No job
            // limits or process membership are changed by either operation.
            var clear=new CompletionAssociation();
            var size=(uint)Marshal.SizeOf(typeof(CompletionAssociation));
            if(!SetInformationJobObject(handle,7,ref clear,size)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot replace the task notification association.");
            port.WithHandle(value=>
            {
                var association=new CompletionAssociation {Key=new UIntPtr(key),Port=value};
                if(!SetInformationJobObject(handle,7,ref association,size)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot watch task completion.");
            });
        }
        public void Dispose() { handle.Dispose(); }
        internal T WithHandle<T>(Func<IntPtr,T> action)
        {
            var held=false;
            try {handle.DangerousAddRef(ref held);return action(handle.DangerousGetHandle());}
            finally {if(held) handle.DangerousRelease();}
        }
        // Deliberately no kill-on-close, termination, priority or resource limits.
    }
}
