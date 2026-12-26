using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    internal static class ProcessIdentity
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Entry
        {
            public uint Size,Usage,Id; public UIntPtr Heap;
            public uint Module,Threads,Parent; public int Priority; public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        }
        [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="Process32FirstW")] private static extern bool First(SafeFileHandle snapshot,ref Entry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="Process32NextW")] private static extern bool Next(SafeFileHandle snapshot,ref Entry entry);
        public static int Parent(int pid,long birth)
        {
            if(birth<=0 || Native.ProcessStartedUtcTicks(pid)!=birth) throw new IOException("The enrollment process changed.");
            using(var snapshot=CreateToolhelp32Snapshot(2,0))
            {
                if(snapshot.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                var entry=new Entry {Size=(uint)Marshal.SizeOf(typeof(Entry))};
                if(First(snapshot,ref entry)) do
                {
                    if(entry.Id!=pid) continue;
                    if(Native.ProcessStartedUtcTicks(pid)!=birth) throw new IOException("The enrollment process exited during verification.");
                    return checked((int)entry.Parent);
                }while(Next(snapshot,ref entry));
            }
            throw new IOException("The enrollment parent is unavailable.");
        }
        public static void VerifyHelper(int helper,long helperBirth,int shell,long shellBirth,string executable)
        {
            if(shellBirth<=0 || helperBirth<shellBirth || Native.ProcessStartedUtcTicks(shell)!=shellBirth || Parent(helper,helperBirth)!=shell)
                throw new IOException("The enrollment helper does not belong to its declared shell.");
            using(var process=Process.GetProcessById(helper))
                if(!String.Equals(Path.GetFullPath(process.MainModule.FileName),Path.GetFullPath(executable),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Unexpected enrollment helper executable.");
        }
    }
}
