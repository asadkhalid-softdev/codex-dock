using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using CodexDock;

internal static class TaskEnrollmentProbe
{
    private static string stage="validate";
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size,Usage,Id; public UIntPtr Heap;
        public uint Module,Threads,Parent; public int Priority; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
    }
    [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="Process32FirstW")] private static extern bool Process32First(SafeFileHandle snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="Process32NextW")] private static extern bool Process32Next(SafeFileHandle snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool belongs);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint access,out SafeFileHandle token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetTokenInformation(SafeFileHandle token,int type,out int value,int size,out int returned);

    private static int ParentId(int own)
    {
        using(var snapshot=CreateToolhelp32Snapshot(2,0))
        {
            if(snapshot.IsInvalid) throw new IOException("Process snapshot unavailable.");
            var entry=new ProcessEntry {Size=(uint)Marshal.SizeOf(typeof(ProcessEntry))};
            if(Process32First(snapshot,ref entry)) do {if(entry.Id==own) return checked((int)entry.Parent);} while(Process32Next(snapshot,ref entry));
            throw new IOException("Parent process identity unavailable.");
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length==2 && args[0]=="--probe-descendant") {var ms=Int32.Parse(args[1]);if(ms<1000 || ms>20000) throw new ArgumentException("Invalid test duration.");Thread.Sleep(ms);return 0;}
            var inspect=args.Length==1 && args[0]=="--inspect";
            var observe=args.Length==4 && args[2]=="--observe";
            var enroll=(args.Length==2 || observe) && (args[0]=="--enroll-shell" || args[0]=="--enroll-shell-unnamed");
            if(!inspect && !enroll) throw new ArgumentException("Use --inspect, or --enroll-shell[-unnamed] followed by the dedicated test folder.");
            string metadataPath=null;
            if(enroll)
            {
                // Known-folder APIs are redirected inside the real AppContainer.
                // The caller must provide the intended physical test workspace.
                var workspace=Path.GetFullPath(args[1]);
                if(!workspace.TrimEnd('\\').EndsWith(@"\CodexDock\feasibility\workspace-beta",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Enrollment requires the dedicated Codex Dock beta workspace.");
                if(!String.Equals(Native.CanonicalDirectory(Environment.CurrentDirectory),Native.CanonicalDirectory(workspace),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Shell enrollment only runs in the dedicated beta test folder.");
                if(observe)
                {
                    Guid identifier;
                    if(!Guid.TryParseExact(args[3],"N",out identifier)) throw new ArgumentException("Observation requires a fresh test ID.");
                    metadataPath=Path.Combine(workspace,"dock-enrollment-"+args[3]+".json");
                    if(File.Exists(metadataPath) || File.Exists(metadataPath+".ack")) throw new IOException("Observation files already exist; use a fresh test ID.");
                }
            }
            using(var own=Process.GetCurrentProcess())
            using(var parent=Process.GetProcessById(ParentId(own.Id)))
            {
                if(parent.ProcessName!="pwsh" && parent.ProcessName!="powershell") throw new IOException("The probe parent must be the test PowerShell process.");
                var birth=Native.ProcessStartedUtcTicks(parent.Id);
                if(birth<=0 || birth>Native.ProcessStartedUtcTicks(own.Id)) throw new IOException("The parent identity changed.");
                int? appContainer=null;
                SafeFileHandle token;
                if(OpenProcessToken(GetCurrentProcess(),8,out token))
                using(token) {int value,returned;if(GetTokenInformation(token,29,out value,4,out returned)) appContainer=value;}
                bool inJob;
                if(!IsProcessInJob(GetCurrentProcess(),IntPtr.Zero,out inJob)) throw new IOException("Job membership unavailable.");
                string groupName=null; long? remoteHandle=null;
                if(enroll)
                {
                    // This is a feasibility test, not an idle proof. There are no
                    // limits or kill-on-close flags. Only this test's shell is added.
                    groupName=args[0]=="--enroll-shell-unnamed" ? null : "Local\\CodexDock.EnrollmentProbe."+Guid.NewGuid().ToString("N");
                    stage="create job";
                    using(var group=ProcessGroup.Create(groupName))
                    {
                        if(Native.ProcessStartedUtcTicks(parent.Id)!=birth) throw new IOException("The test shell identity changed.");
                        stage="enroll shell";group.Add(parent);
                        stage="enroll probe";group.Add(own);
                        stage="preserve handle";remoteHandle=group.KeepAliveIn(parent);
                        stage="verify membership";
                        if(!group.ProcessIds().Contains(parent.Id)) throw new IOException("The test shell was not enrolled.");
                    }
                }
                var record=new EnrollmentRecord {schema=1,appContainer=appContainer,alreadyInJob=inJob,parentPid=parent.Id,parentStartedUtcTicks=birth,probePid=own.Id,probeStartedUtcTicks=Native.ProcessStartedUtcTicks(own.Id),enrolled=enroll,groupName=groupName,parentJobHandle=remoteHandle};
                if(observe)
                {
                    stage="publish observation";
                    var serialized=new JavaScriptSerializer().Serialize(record);
                    var temp=metadataPath+".tmp";
                    using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var writer=new StreamWriter(stream)) {writer.Write(serialized);writer.Flush();stream.Flush(true);}
                    File.Move(temp,metadataPath);
                    stage="wait for observer";
                    var wait=Stopwatch.StartNew();
                    while(!File.Exists(metadataPath+".ack") && wait.ElapsedMilliseconds<30000) Thread.Sleep(25);
                    if(!File.Exists(metadataPath+".ack")) throw new IOException("The external observer did not acknowledge the retained job.");
                    stage="launch tracked descendant";
                    using(var child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--probe-descendant 8000") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}))
                    {record.childPid=child.Id;Thread.Sleep(250);}
                }
                Console.WriteLine(new JavaScriptSerializer().Serialize(record));
            }
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(stage+": "+error.GetType().Name+": "+error.Message);return 1;}
    }
}
