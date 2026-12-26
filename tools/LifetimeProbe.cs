using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using CodexDock;

// Dedicated beta-workspace test only. A unique release file lets the observer
// sample an active parent/child before allowing normal completion. Every wait
// also has a three-minute upper bound; no persistent service is installed.
internal static class LifetimeProbe
{
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint access,out SafeFileHandle token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetTokenInformation(SafeFileHandle token,int type,out int value,int size,out int returned);
    private static void Publish(string path,object value)
    {
        using(var stream=new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(stream)) {writer.Write(new JavaScriptSerializer().Serialize(value));writer.Flush();stream.Flush(true);}
        File.Move(path+".tmp",path);
    }
    private static int Main(string[] args)
    {
        try
        {
            Guid ticket;
            if(args.Length!=2 || (args[0]!="--wait" && args[0]!="--spawn" && args[0]!="--child") || !Guid.TryParseExact(args[1],"N",out ticket))
                throw new ArgumentException("Supply --wait or --spawn and a fresh test ID.");
            var workspace=Native.CanonicalDirectory(Environment.CurrentDirectory);
            if(!workspace.EndsWith(@"\CodexDock\feasibility\workspace-beta\",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Only the dedicated beta test workspace is supported.");
            var prefix=Path.Combine(workspace,"dock-lifetime-"+args[1]);
            var release=prefix+".release";
            using(var own=Process.GetCurrentProcess())
            {
                int? appContainer=null;SafeFileHandle token;
                if(OpenProcessToken(own.Handle,8,out token))
                using(token) {int value,returned;if(GetTokenInformation(token,29,out value,4,out returned)) appContainer=value;}
                if(args[0]=="--child")
                {
                    Publish(prefix+".child.json",new {pid=own.Id,birth=own.StartTime.ToUniversalTime().Ticks,appContainer=appContainer});
                    var watch=Stopwatch.StartNew();
                    while(!File.Exists(release) && watch.ElapsedMilliseconds<180000) Thread.Sleep(100);
                    return File.Exists(release) ? 0 : 2;
                }
                if(File.Exists(release) || File.Exists(prefix+".json") || File.Exists(prefix+".child.json")) throw new IOException("Use a fresh test ID.");
                using(var child=Process.Start(new ProcessStartInfo(own.MainModule.FileName,"--child "+args[1])
                    {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=workspace}))
                {
                    var record=new {pid=own.Id,birth=own.StartTime.ToUniversalTime().Ticks,appContainer=appContainer,childPid=child.Id,childBirth=child.StartTime.ToUniversalTime().Ticks,mode=args[0]};
                    Publish(prefix+".json",record);Console.WriteLine(new JavaScriptSerializer().Serialize(record));Console.Out.Flush();
                    if(args[0]=="--spawn") return 0;
                    if(!child.WaitForExit(185000)) throw new IOException("The bounded child wait did not complete.");
                    Console.WriteLine("DOCK_LIFETIME_FINISHED");return child.ExitCode;
                }
            }
        }
        catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
}
