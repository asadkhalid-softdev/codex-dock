using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

// Dedicated beta fixture only. Leaves native jobs/limits/handles unchanged.
internal static class NativeJobLifetimeProbe
{
    private static void Publish(string path,object value)
    {
        using(var file=new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.Read))
        using(var writer=new StreamWriter(file)) {writer.Write(new JavaScriptSerializer().Serialize(value));writer.Flush();file.Flush(true);}
        File.Move(path+".tmp",path);
    }
    private static int Main(string[] args)
    {
        Guid ticket;
        if(args.Length!=2 || (args[0]!="--parent" && args[0]!="--child") || !Guid.TryParseExact(args[1],"N",out ticket)) return 2;
        var cwd=Path.GetFullPath(Environment.CurrentDirectory);
        if(!cwd.TrimEnd('\\').EndsWith(@"\CodexDock\feasibility\workspace-beta",StringComparison.OrdinalIgnoreCase)) return 2;
        var prefix=Path.Combine(cwd,"dock-native-job-"+args[1]);var clock=Stopwatch.StartNew();
        if(args[0]=="--child")
        {
            Publish(prefix+".child-ready.json",new {ticket=args[1],inspection=NativeJobInspector.Capture()});
            while(!File.Exists(prefix+".child-release") && clock.ElapsedMilliseconds<40000) Thread.Sleep(20);
            var released=File.Exists(prefix+".child-release");
            Publish(prefix+".child-ended.json",new {ticket=args[1],released=released});return released ? 0 : 1;
        }
        var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
        using(var child=Process.Start(new ProcessStartInfo(executable,"--child "+args[1]) {UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}))
        {
            Publish(prefix+".parent-ready.json",new {ticket=args[1],inspection=NativeJobInspector.Capture(),childPid=child.Id,childBirth=child.StartTime.ToUniversalTime().Ticks});
            while(!File.Exists(prefix+".parent-release") && clock.ElapsedMilliseconds<20000) Thread.Sleep(20);
            var released=File.Exists(prefix+".parent-release");
            Console.WriteLine(new JavaScriptSerializer().Serialize(new {ticket=args[1],parentReleased=released,childPid=child.Id,childStillAlive=!child.HasExited}));
            return released ? 0 : 1;
        }
    }
}
