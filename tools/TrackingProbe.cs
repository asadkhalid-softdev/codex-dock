using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using CodexDock;

internal static class TrackingProbe
{
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length<1) throw new ArgumentException("Supply the exact test profile ID.");
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock");
            var profile=new ProfileStore(root).Read().Single(p=>p.Id==args[0]);
            if(profile.IsDefault) throw new InvalidOperationException("This development probe refuses the default profile.");
            var coordinator=new OwnershipCoordinator(root);
            var watch=Stopwatch.StartNew(); coordinator.PrepareTracking(profile);
            coordinator.RequireTracking(profile);
            var records=coordinator.Read().ProcessGroups.Where(g=>g.Account==profile.Id).ToList();
            Console.WriteLine("Tracking ready in "+watch.ElapsedMilliseconds+" ms; groups="+records.Count);
            var duration=args.Length>1 ? Int32.Parse(args[1]) : 0;
            var timer=Stopwatch.StartNew();
            var previous=""; var busySamples=0; var maxMembers=0;
            do
            {
                var ids=records.SelectMany(record=>{using(var group=ProcessGroup.Open(record.Name)) return group.ProcessIds();}).ToList();
                var idle=TaskProcessTracker.VerifyIdle(profile,records);
                if(!idle) busySamples++; maxMembers=Math.Max(maxMembers,ids.Count);
                var state="members="+ids.Count+" idle="+idle;
                if(state!=previous) {Console.WriteLine(DateTime.UtcNow.ToString("o")+" "+state);Console.Out.Flush();previous=state;}
                if(duration==0) break;
                Thread.Sleep(1000);
            }while(timer.ElapsedMilliseconds<duration*1000);
            Console.WriteLine("Completed monitoring: maxMembers="+maxMembers+", busySamples="+busySamples);
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}
