using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

// Development diagnostic only. Reads the caller's immediate native job by
// passing NULL; never creates, assigns, duplicates, retains or changes a job.
internal static class NativeJobInspector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime,JobTime;
        public uint Flags;
        public UIntPtr MinimumWorkingSet,MaximumWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint Priority,Scheduling;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Io {public ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes;}
    [StructLayout(LayoutKind.Sequential)] private struct Extended
    {public Limits Basic;public Io Io;public UIntPtr ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;}
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool belongs);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool QueryInformationJobObject(IntPtr job,int type,IntPtr data,uint size,out uint returned);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint access,out SafeFileHandle token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetTokenInformation(SafeFileHandle token,int type,out int value,int size,out int returned);
    private static object Inspect(int own)
    {
        bool belongs;if(!IsProcessInJob(GetCurrentProcess(),IntPtr.Zero,out belongs)) return new {verified=false,error=Marshal.GetLastWin32Error()};
        if(!belongs) return new {verified=true,inJob=false};
        var size=Marshal.SizeOf(typeof(Extended));var buffer=Marshal.AllocHGlobal(size);uint returned;uint flags;
        try
        {
            if(!QueryInformationJobObject(IntPtr.Zero,9,buffer,(uint)size,out returned)) return new {verified=false,inJob=true,limitsError=Marshal.GetLastWin32Error()};
            flags=((Extended)Marshal.PtrToStructure(buffer,typeof(Extended))).Basic.Flags;
        }
        finally {Marshal.FreeHGlobal(buffer);}
        for(var bytes=4096;bytes<=65536;bytes*=2)
        {
            buffer=Marshal.AllocHGlobal(bytes);
            try
            {
                if(QueryInformationJobObject(IntPtr.Zero,3,buffer,(uint)bytes,out returned))
                {
                    var assigned=Marshal.ReadInt32(buffer,0);var count=Marshal.ReadInt32(buffer,4);
                    if(count<0 || count>4096 || count>(bytes-8)/IntPtr.Size || assigned<count) return new {verified=false,invalidMembership=true};
                    if(count<assigned) continue;
                    var members=new List<int>();for(var index=0;index<count;index++) members.Add(checked((int)Marshal.ReadIntPtr(buffer,8+index*IntPtr.Size).ToInt64()));
                    return new {verified=members.Contains(own),inJob=true,limitFlags=flags,killOnClose=(flags&0x2000)!=0,
                        breakaway=(flags&0x800)!=0,silentBreakaway=(flags&0x1000)!=0,members=members};
                }
                var error=Marshal.GetLastWin32Error();if(error!=234) return new {verified=false,inJob=true,membershipError=error,limitFlags=flags};
            }
            finally {Marshal.FreeHGlobal(buffer);}
        }
        return new {verified=false,excessiveMembership=true};
    }
    internal static object Capture()
    {
        int? appContainer=null;SafeFileHandle token;
        if(OpenProcessToken(GetCurrentProcess(),8,out token))
        using(token) {int value,returned;if(GetTokenInformation(token,29,out value,4,out returned)) appContainer=value;}
        using(var own=Process.GetCurrentProcess())
            return new {schema=1,diagnosticOnly=true,pid=own.Id,birth=own.StartTime.ToUniversalTime().Ticks,
                appContainer=appContainer,basicSize=Marshal.SizeOf(typeof(Limits)),extendedSize=Marshal.SizeOf(typeof(Extended)),immediateJob=Inspect(own.Id)};
    }
    private static int Main(string[] args)
    {
        if(args.Length!=1 || args[0]!="--inspect-native-job" || IntPtr.Size!=8) return 2;
        Console.WriteLine(new JavaScriptSerializer().Serialize(Capture()));
        return 0;
    }
}
