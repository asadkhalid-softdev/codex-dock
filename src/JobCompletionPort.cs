using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    internal sealed class CompletionPortHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private CompletionPortHandle() : base(true) {}
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr value);
        protected override bool ReleaseHandle() {return CloseHandle(handle);}
    }

    internal sealed class JobNotification
    {
        public uint Message;
        public ulong Key;
        public long ProcessId;
        public bool Wake {get {return Message==0 && Key==0;}}
        public bool EmptyHint {get {return Message==4 && Key!=0;}}
    }

    // One consumer can watch many command jobs through a single kernel queue.
    // Notifications are hints, not an idle proof: delivery is not guaranteed.
    // Reconcile on startup, periodically while active, and before handoff using
    // the kernel membership APIs; never infer empty from an absent message.
    internal sealed class JobCompletionPort : IDisposable
    {
        [DllImport("kernel32.dll",SetLastError=true)] private static extern CompletionPortHandle CreateIoCompletionPort(IntPtr file,IntPtr existing,UIntPtr key,uint concurrency);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetQueuedCompletionStatus(CompletionPortHandle port,out uint message,out UIntPtr key,out IntPtr value,uint milliseconds);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool PostQueuedCompletionStatus(CompletionPortHandle port,uint message,UIntPtr key,IntPtr value);
        private readonly CompletionPortHandle handle;
        public JobCompletionPort()
        {
            handle=CreateIoCompletionPort(new IntPtr(-1),IntPtr.Zero,UIntPtr.Zero,1);
            if(handle.IsInvalid) {var error=Marshal.GetLastWin32Error();handle.Dispose();throw new Win32Exception(error,"Cannot create task notifications.");}
        }
        internal void WithHandle(Action<IntPtr> use)
        {
            bool added=false;
            try {handle.DangerousAddRef(ref added);use(handle.DangerousGetHandle());}
            finally {if(added) handle.DangerousRelease();}
        }
        public JobNotification Wait(int milliseconds)
        {
            if(milliseconds<0 || milliseconds>60000) throw new ArgumentOutOfRangeException("milliseconds");
            uint message;UIntPtr key;IntPtr value;
            if(GetQueuedCompletionStatus(handle,out message,out key,out value,(uint)milliseconds))
                return new JobNotification {Message=message,Key=key.ToUInt64(),ProcessId=value.ToInt64()};
            var error=Marshal.GetLastWin32Error();
            if(error==258 && value==IntPtr.Zero) return null;
            throw new Win32Exception(error,"Task notification queue failed; kernel reconciliation is required.");
        }
        public void Wake()
        {
            if(!PostQueuedCompletionStatus(handle,0,UIntPtr.Zero,IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot wake the task monitor.");
        }
        public void Dispose() {handle.Dispose();}
    }
}
