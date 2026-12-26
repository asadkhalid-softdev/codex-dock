using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text;

namespace CodexDock
{
    // Assign the new process to a job during CreateProcess, rather than trying
    // to collect already-running descendants afterwards. This does not claim
    // crash-transaction guarantees for a CreateProcess call that never returns.
    internal static class JobProcess
    {
        private sealed class CreationReceipt {public ProcessGroup Group;public int Sequence,Pid;public long Birth;}
        private static readonly ConditionalWeakTable<Process,CreationReceipt> receipts=new ConditionalWeakTable<Process,CreationReceipt>();
        internal static bool FirstCreationReceipt(Process entry,ProcessGroup group,out int pid,out long birth)
        {
            CreationReceipt receipt;pid=0;birth=0;
            if(entry==null || !receipts.TryGetValue(entry,out receipt) || !Object.ReferenceEquals(receipt.Group,group) || receipt.Sequence!=1 || group.NativeLaunches!=1 || group.ExistingAssignmentUsed) return false;
            pid=receipt.Pid;birth=receipt.Birth;return true;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct StartupInfo
        {
            public uint Size;public IntPtr Reserved,Desktop,Title;
            public uint X,Y,XSize,YSize,XChars,YChars,Fill,Flags;
            public ushort Show,ReservedSize;public IntPtr ReservedBytes,Input,Output,Error;
        }
        [StructLayout(LayoutKind.Sequential)] private struct StartupInfoEx {public StartupInfo Info;public IntPtr Attributes;}
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo {public IntPtr Process,Thread;public uint Pid,Tid;}
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,uint flags,ref UIntPtr bytes);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool UpdateProcThreadAttribute(IntPtr list,uint flags,UIntPtr attribute,IntPtr value,UIntPtr bytes,IntPtr previous,IntPtr returned);
        [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="CreateProcessW")]
        private static extern bool CreateProcess(string app,StringBuilder command,IntPtr processSecurity,IntPtr threadSecurity,bool inherit,uint flags,IntPtr environment,string cwd,ref StartupInfoEx info,out ProcessInfo process);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        public static Process Start(ProcessStartInfo start,ProcessGroup group)
        {
            if(start==null || group==null || start.UseShellExecute || start.RedirectStandardInput || start.RedirectStandardOutput || start.RedirectStandardError ||
                !String.IsNullOrEmpty(start.UserName) || !String.IsNullOrEmpty(start.Domain) || start.Verb.Length>0)
                throw new ArgumentException("Creation-time tracking requires a direct launch without stream redirection or alternate credentials.");
            var exe=Path.GetFullPath(start.FileName);
            var exeRoot=Path.GetPathRoot(start.FileName);
            if(String.IsNullOrEmpty(exeRoot) || exeRoot.Length<3 || !exeRoot.EndsWith("\\",StringComparison.Ordinal) || !File.Exists(exe) || exe.IndexOf('\0')>=0 || start.Arguments.IndexOf('\0')>=0)
                throw new ArgumentException("An existing absolute executable path is required.");
            var cwd=String.IsNullOrEmpty(start.WorkingDirectory) ? Environment.CurrentDirectory : Path.GetFullPath(start.WorkingDirectory);
            if(!Directory.Exists(cwd)) throw new DirectoryNotFoundException("The launch working directory is unavailable.");
            var command=new StringBuilder(DesktopRuntime.Quote(exe)+(start.Arguments.Length==0 ? "" : " "+start.Arguments));
            if(command.Length>=32767) throw new ArgumentException("The native command line is too long.");
            var environment=new StringBuilder();
            foreach(var key in start.EnvironmentVariables.Keys.Cast<string>().OrderBy(k=>k,StringComparer.OrdinalIgnoreCase))
            {
                var value=start.EnvironmentVariables[key];
                if(key.IndexOf('\0')>=0 || key.IndexOf('=')>=0 || value==null || value.IndexOf('\0')>=0) throw new ArgumentException("Invalid launch environment.");
                environment.Append(key).Append('=').Append(value).Append('\0');
            }
            environment.Append('\0');
            return group.WithHandle(handle=>
            {
                UIntPtr bytes=UIntPtr.Zero;
                InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref bytes);
                if(bytes.ToUInt64()<1 || bytes.ToUInt64()>1024*1024) throw new Win32Exception(Marshal.GetLastWin32Error(),"Native launch attributes are unavailable.");
                var attributes=Marshal.AllocHGlobal(checked((int)bytes.ToUInt64()));
                var jobs=Marshal.AllocHGlobal(IntPtr.Size);var variables=IntPtr.Zero;var initialized=false;
                try
                {
                    if(!InitializeProcThreadAttributeList(attributes,1,0,ref bytes)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot initialize native launch attributes.");
                    initialized=true;Marshal.WriteIntPtr(jobs,handle);
                    // PROC_THREAD_ATTRIBUTE_JOB_LIST. No parent-process spoofing,
                    // inherited handle list, or execution/sandbox-policy override.
                    if(!UpdateProcThreadAttribute(attributes,0,new UIntPtr(0x0002000D),jobs,new UIntPtr((uint)IntPtr.Size),IntPtr.Zero,IntPtr.Zero))
                        throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot request creation-time process tracking.");
                    variables=Marshal.StringToHGlobalUni(environment.ToString());
                    var info=new StartupInfoEx {Info=new StartupInfo {Size=(uint)Marshal.SizeOf(typeof(StartupInfoEx)),Flags=1,
                        Show=start.WindowStyle==ProcessWindowStyle.Hidden ? (ushort)0 : start.WindowStyle==ProcessWindowStyle.Minimized ? (ushort)2 : start.WindowStyle==ProcessWindowStyle.Maximized ? (ushort)3 : (ushort)1},Attributes=attributes};
                    ProcessInfo created;
                    if(!CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,false,0x00080000|0x00000400|(start.CreateNoWindow ? 0x08000000u : 0u),variables,cwd,ref info,out created))
                        throw new Win32Exception(Marshal.GetLastWin32Error(),"Native tracked launch failed; no untracked retry was attempted.");
                    var sequence=group.NoteNativeLaunch();
                    try
                    {
                        long born,exited,kernel,user;
                        if(!GetProcessTimes(created.Process,out born,out exited,out kernel,out user)) throw new Win32Exception(Marshal.GetLastWin32Error(),"The new process identity is unavailable; any surviving work was left running.");
                        var process=Process.GetProcessById(checked((int)created.Pid));
                        try
                        {
                            // Pin a process handle while it is still alive;
                            // Framework Process objects opened by ID otherwise
                            // cannot report the exit code after the PID vanishes.
                            var pinned=process.Handle;
                            if(process.StartTime.ToUniversalTime().Ticks!=DateTime.FromFileTimeUtc(born).Ticks || !group.ProcessIds().Contains(process.Id))
                                throw new IOException("Creation-time process membership could not be verified; any surviving work was left running.");
                            receipts.Add(process,new CreationReceipt {Group=group,Sequence=sequence,Pid=process.Id,Birth=DateTime.FromFileTimeUtc(born).Ticks});
                            return process;
                        }
                        catch {process.Dispose();throw;}
                    }
                    finally {CloseHandle(created.Thread);CloseHandle(created.Process);}
                }
                finally
                {
                    if(variables!=IntPtr.Zero) Marshal.FreeHGlobal(variables);
                    if(initialized) DeleteProcThreadAttributeList(attributes);
                    Marshal.FreeHGlobal(jobs);Marshal.FreeHGlobal(attributes);
                }
            });
        }
    }
}
