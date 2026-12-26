using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using CodexDock;

// Read-only resource snapshots, never an ownership/idle proof. Parent trees can
// miss detached processes or work in shared services; preserve that limitation
// instead of treating measured CPU/memory as a complete profile boundary.
internal static class RuntimeMetricsProbe
{
    private sealed class Root
    {
        public string Profile {get;set;}
        public int Pid {get;set;}
        public long Birth {get;set;}
    }
    private sealed class Node {public int Pid,Parent;public long Birth;public string Name;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Entry
    {
        public uint Size,Usage,Id;public UIntPtr Heap;public uint Module,Threads,Parent;public int Priority;public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public uint Size,Faults;
        public UIntPtr PeakWorkingSet,WorkingSet,PeakPagedPool,PagedPool,PeakNonPagedPool,NonPagedPool,PageFile,PeakPageFile,Private;
    }
    [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="Process32FirstW")] private static extern bool First(SafeFileHandle snapshot,ref Entry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="Process32NextW")] private static extern bool Next(SafeFileHandle snapshot,ref Entry entry);
    [DllImport("psapi.dll",SetLastError=true)] private static extern bool GetProcessMemoryInfo(IntPtr process,ref Memory counters,uint size);
    private sealed class Metric
    {
        public string Profile {get;set;}
        public int Pid {get;set;}
        public long Birth {get;set;}
        public string Name {get;set;}
        public string Priority {get;set;}
        public double CpuMilliseconds {get;set;}
        public long PrivateBytes {get;set;}
        public long WorkingSetBytes {get;set;}
    }
    private static Dictionary<int,Node> Nodes()
    {
        var result=new Dictionary<int,Node>();
        using(var snapshot=CreateToolhelp32Snapshot(2,0))
        {
            if(snapshot.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var entry=new Entry {Size=(uint)Marshal.SizeOf(typeof(Entry))};
            if(First(snapshot,ref entry)) do
            {
                result[(int)entry.Id]=new Node {Pid=(int)entry.Id,Parent=(int)entry.Parent,Name=Path.GetFileNameWithoutExtension(entry.Name)};
            }while(Next(snapshot,ref entry));
        }
        return result;
    }
    private static Dictionary<int,Root> Owners(Dictionary<int,Node> nodes,List<Root> roots,int sampler)
    {
        var result=new Dictionary<int,Root>();var queue=new Queue<Node>();
        foreach(var root in roots)
        {
            Node node;
            if(root.Pid==sampler || !nodes.TryGetValue(root.Pid,out node) || Native.ProcessStartedUtcTicks(root.Pid)!=root.Birth) continue;
            node.Birth=root.Birth;result[node.Pid]=root;queue.Enqueue(node);
        }
        var children=nodes.Values.ToLookup(n=>n.Parent);
        while(queue.Count>0)
        {
            var parent=queue.Dequeue();
            foreach(var child in children[parent.Pid])
            {
                if(child.Pid==sampler || result.ContainsKey(child.Pid)) continue;
                child.Birth=Native.ProcessStartedUtcTicks(child.Pid);
                if(child.Birth<=0 || child.Birth<parent.Birth) continue;
                result[child.Pid]=result[parent.Pid];queue.Enqueue(child);
            }
        }
        return result;
    }
    private static int Main(string[] args)
    {
        try
        {
            int seconds;
            if(args.Length<3 || args.Length>5 || args[0]!="--sample" || !Int32.TryParse(args[1],out seconds) || seconds<5 || seconds>120 ||
                (args.Length!=3 && args.Length!=5)) throw new ArgumentException("Supply --sample seconds label [companion-pid companion-creation-ticks], duration 5..120 seconds.");
            var registry=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock");
            // Do not call ProfileStore.Read: its normal recovery/persistence
            // path can create a registry. This diagnostic only opens an
            // existing file and validates its contents without writing it.
            DockSettings settings;
            using(var file=new FileStream(Path.Combine(registry,"profiles.json"),FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var reader=new StreamReader(file)) settings=new JavaScriptSerializer().Deserialize<DockSettings>(reader.ReadToEnd());
            ProfileIsolation.Validate(settings);
            var profiles=settings.Profiles;var instances=DesktopRuntime.Inventory();var roots=new List<Root>();
            foreach(var instance in instances)
            {
                var matching=profiles.Where(p=>DesktopRuntime.Matches(p,instance)).ToList();
                if(matching.Count!=1) throw new IOException("A running account has no unique registered profile; measurement was not attributed by guess.");
                var birth=Native.ProcessStartedUtcTicks(instance.Pid);
                if(birth<=0) throw new IOException("Account process creation identity is unavailable.");
                roots.Add(new Root {Profile=matching[0].Id,Pid=instance.Pid,Birth=birth});
            }
            if(roots.Count==0) throw new IOException("No running account processes to measure.");
            if(roots.GroupBy(r=>r.Profile).Any(g=>g.Count()!=1)) throw new IOException("Duplicate running instances for one profile cannot be attributed uniquely.");
            if(args.Length==5)
            {
                var pid=Int32.Parse(args[3]);var birth=Int64.Parse(args[4]);
                if(birth<=0 || Native.ProcessStartedUtcTicks(pid)!=birth || roots.Any(r=>r.Pid==pid)) throw new IOException("Companion identity is invalid.");
                roots.Add(new Root {Profile="companion",Pid=pid,Birth=birth});
            }
            var json=new JavaScriptSerializer {MaxJsonLength=16*1024*1024};
            var previous=new Dictionary<string,double>();var samples=new List<object>();var timer=Stopwatch.StartNew();var previousMs=0.0;
            using(var own=Process.GetCurrentProcess())
            {
                for(var sample=0;sample<=seconds;sample++)
                {
                    var target=sample*1000.0;var delay=target-timer.Elapsed.TotalMilliseconds;if(delay>0) Thread.Sleep((int)delay);
                    var nodes=Nodes();var owners=Owners(nodes,roots,own.Id);var metrics=new List<Metric>();var failed=0;
                    foreach(var pair in owners)
                    {
                        var node=nodes[pair.Key];var owner=pair.Value;
                        try
                        {
                            using(var process=Process.GetProcessById(node.Pid))
                            {
                                var birth=process.StartTime.ToUniversalTime().Ticks;
                                if(birth!=node.Birth) {failed++;continue;}
                                var memory=new Memory {Size=(uint)Marshal.SizeOf(typeof(Memory))};
                                if(!GetProcessMemoryInfo(process.Handle,ref memory,memory.Size)) {failed++;continue;}
                                metrics.Add(new Metric {Profile=owner.Profile,Pid=node.Pid,Birth=birth,Name=node.Name,Priority=process.PriorityClass.ToString(),
                                    CpuMilliseconds=process.TotalProcessorTime.TotalMilliseconds,PrivateBytes=(long)memory.Private.ToUInt64(),WorkingSetBytes=(long)memory.WorkingSet.ToUInt64()});
                            }
                        }
                        catch(ArgumentException) {failed++;}catch(System.ComponentModel.Win32Exception) {failed++;}catch(InvalidOperationException) {failed++;}
                    }
                    var now=timer.Elapsed.TotalMilliseconds;var interval=now-previousMs;
                    var summary=roots.Select(root=>
                    {
                        var group=metrics.Where(m=>m.Profile==root.Profile).ToList();double cpu=0;var unmatched=0;
                        foreach(var metric in group)
                        {
                            double prior;var key=metric.Pid+"|"+metric.Birth;
                            if(previous.TryGetValue(key,out prior)) cpu+=Math.Max(0,metric.CpuMilliseconds-prior);else unmatched++;
                        }
                        return new {profile=root.Profile,rootIdentityMatches=Native.ProcessStartedUtcTicks(root.Pid)==root.Birth,processes=group.Count,
                            cpuOneCorePercent=sample==0 ? (double?)null : cpu/interval*100,cpuMachinePercent=sample==0 ? (double?)null : cpu/interval*100/Environment.ProcessorCount,
                            privateBytes=group.Sum(m=>m.PrivateBytes),workingSetSumBytes=group.Sum(m=>m.WorkingSetBytes),unmatchedCpuIntervals=unmatched,
                            priorities=group.Select(m=>m.Priority).Distinct().ToArray()};
                    }).ToList();
                    samples.Add(new {utc=DateTime.UtcNow.ToString("o"),elapsedMilliseconds=now,intervalMilliseconds=interval,failedMetrics=failed,summary=summary,processes=metrics});
                    previous=metrics.ToDictionary(m=>m.Pid+"|"+m.Birth,m=>m.CpuMilliseconds);previousMs=now;
                }
                Console.WriteLine(json.Serialize(new {schema=1,label=args[2],logicalProcessors=Environment.ProcessorCount,roots=roots,samples=samples,
                    samplerCpuMilliseconds=own.TotalProcessorTime.TotalMilliseconds,
                    limitations=new[]{"Parent-tree snapshots can omit detached processes and shared-service work.","CPU excludes work in processes missing from either interval endpoint.","Working-set sums can count shared pages multiple times; private bytes are separate.","Sampler process and its descendants are excluded. This is not a native-idle proof."}}));
            }
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
}
