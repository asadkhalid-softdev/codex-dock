using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CodexDock;

internal static class ProviderProcessMetadataTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    public static int Fixture()
    {
        Console.WriteLine("ready");string line;
        while((line=Console.ReadLine())!=null)
        {
            if(line=="exit") return 0;
            if(!line.StartsWith("set64:",StringComparison.Ordinal)) return 2;
            Environment.SetEnvironmentVariable("CODEX_HOME",Encoding.Unicode.GetString(Convert.FromBase64String(line.Substring(6))));Console.WriteLine("changed");
        }
        return 0;
    }
    private static string Line(Process process)
    {var read=process.StandardOutput.ReadLineAsync();if(!read.Wait(5000)) throw new Exception("The metadata fixture did not acknowledge startup/change.");return read.Result;}
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"provider-metadata-α=β");Directory.CreateDirectory(directory);
        var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;var hash=RuntimeCompatibility.Hash(exe);
        var script="--provider-metadata-fixture";
        var start=new ProcessStartInfo(exe,script) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,WorkingDirectory=directory};
        var home=Path.Combine(directory,"home-α=β-🙂");var creative=Path.Combine(directory,"creative-γ");var secret="DOCK_PRIVATE_ENV_"+Guid.NewGuid().ToString("N");
        start.EnvironmentVariables["CODEX_HOME"]=home;start.EnvironmentVariables["CREATIVE_PRODUCTION_HOME"]=creative;
        start.EnvironmentVariables["USERPROFILE"]=directory;start.EnvironmentVariables["NODE_OPTIONS"]="--import="+secret;
        start.EnvironmentVariables["NODE_PATH"]=secret;start.EnvironmentVariables["DOCK_UNRELATED_SECRET"]=secret;
        using(var process=Process.Start(start))
        {
            var birth=process.StartTime.ToUniversalTime().Ticks;var pinned=process.Handle;
            try
            {
                Assert(Line(process)=="ready","The target fixture is confirmed running before process-memory inspection.");
                ProviderMetadataSnapshot first;
                try { first=ProviderProcessMetadata.Read(process.Id,birth,hash,script); }
                catch(IOException ex)
                {
                    if(ex.Message!="Provider metadata layout is not qualified for this Windows build." ||
                        Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","") as string=="26300") throw;
                    Console.WriteLine("Verified unsupported provider layout rejection. Live metadata tests require build 26300.");
                    process.StandardInput.WriteLine("exit");
                    Assert(process.WaitForExit(5000) && process.ExitCode==0,"Unsupported layout leaves fixture intact.");
                    return checks;
                }
                Assert(first.Pid==process.Id && first.Birth==birth && Native.CanonicalDirectory(first.WorkingDirectory)==Native.CanonicalDirectory(directory),
                    "A pinned native x64 process returns its actual current directory and exact creation identity.");
                Assert(first.Environment["CODEX_HOME"]==home && first.Environment["CREATIVE_PRODUCTION_HOME"]==creative && first.Environment["USERPROFILE"]==directory,
                    "Selected roots retain Unicode, surrogate pairs and equals signs without confusing environment entry boundaries.");
                Assert(first.Environment["NODE_OPTIONS"]=="present" && first.Environment["NODE_PATH"]=="present" && !new JavaScriptSerializer().Serialize(first).Contains(secret) && first.Environment.Count==5,
                    "Injection fields are presence-only and unrelated secret values never appear in returned metadata.");
                first.Environment["CODEX_HOME"]="forged";
                Assert(ProviderProcessMetadata.Read(process.Id,birth,hash,script).Environment["CODEX_HOME"]==home,
                    "Returned metadata cannot mutate the target process or a subsequent observation.");
                Throws(()=>ProviderProcessMetadata.Read(process.Id,birth+1,hash,script),"A changed process birth is rejected before trusting metadata.");
                Throws(()=>ProviderProcessMetadata.Read(process.Id,birth,new string('0',64),script),"A different executable digest cannot qualify the target process.");
                Throws(()=>ProviderProcessMetadata.Read(process.Id,birth,hash,"--another-script"),"The same executable with another script argument is not the expected provider launch.");
                var next=Path.Combine(directory,"changed-home");process.StandardInput.WriteLine("set64:"+Convert.ToBase64String(Encoding.Unicode.GetBytes(next)));
                Assert(Line(process)=="changed" && ProviderProcessMetadata.Read(process.Id,birth,hash,script).Environment["CODEX_HOME"]==next,
                    "A new observation reads changed live settings rather than returning a cached startup environment.");
                process.StandardInput.WriteLine("exit");
                Assert(process.WaitForExit(5000) && process.ExitCode==0,"The controlled target exits normally without any termination request.");
                Throws(()=>ProviderProcessMetadata.Read(process.Id,birth,hash,script),"A retained exited process object cannot supply live provider metadata.");
            }
            finally {process.StandardInput.Close();if(!process.WaitForExit(5000)) throw new Exception("The bounded metadata fixture did not exit after input closed.");}
        }
        return checks;
    }
}
