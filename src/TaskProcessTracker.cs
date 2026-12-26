using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;

namespace CodexDock
{
    public sealed class TrackedProcessGroup
    {
        public string Name { get; set; }
        public string Account { get; set; }
        public int SeedPid { get; set; }
        public long SeedStartedUtcTicks { get; set; }
        public int AppPid { get; set; }
        public long AppStartedUtcTicks { get; set; }
        public string ExecutionScope { get; set; }
    }

    internal sealed class ProcessNode
    {
        public int Pid;
        public int Parent;
        public string Name;
        public long Started;
        public bool ExecServer;
    }

    internal static class TaskProcessTracker
    {
        private static List<ProcessNode> Snapshot()
        {
            var result=new List<ProcessNode>();
            using(var query=new ManagementObjectSearcher("SELECT ProcessId,ParentProcessId,Name,CreationDate,CommandLine FROM Win32_Process"))
            using(var values=query.Get())
            foreach(ManagementObject value in values)
            using(value)
            {
                var name=Convert.ToString(value["Name"]);
                var created=Convert.ToString(value["CreationDate"]);
                result.Add(new ProcessNode { Pid=Convert.ToInt32(value["ProcessId"]),Parent=Convert.ToInt32(value["ParentProcessId"]),Name=name,
                    Started=String.IsNullOrEmpty(created) ? 0 : ManagementDateTimeConverter.ToDateTime(created).ToUniversalTime().Ticks,
                    ExecServer=String.Equals(name,"codex.exe",StringComparison.OrdinalIgnoreCase) && Convert.ToString(value["CommandLine"]).Contains("exec-server") });
            }
            return result;
        }

        public static List<TrackedProcessGroup> AttachIdle(Profile profile)
        {
            var mains=DesktopRuntime.Inventory().Where(i=>DesktopRuntime.Matches(profile,i)).ToList();
            if(mains.Count!=1) throw new IOException("Open exactly one window process for this profile before enabling task tracking.");
            var snapshot=Snapshot();
            var app=snapshot.Single(n=>n.Pid==mains[0].Pid);
            var seeds=snapshot.Where(n=>n.Parent==mains[0].Pid && n.ExecServer).ToList();
            if(seeds.Count!=1) throw new IOException("This Desktop build did not expose one identifiable command server. Task tracking is unavailable.");
            var results=new List<TrackedProcessGroup>();
            foreach(var seed in seeds)
            {
                if(seed.Started==0) throw new IOException("Cannot establish command-server process identity.");
                // Refuse to adopt an already busy command server. Previously
                // detached children cannot be proved absent by a tree scan.
                if(Descendants(snapshot,seed).Any(n=>!IsConsoleHost(n))) throw new IOException("Finish this account's local commands before enabling task tracking.");
                var name="Local\\CodexDock.Tasks."+profile.Id+"."+seed.Pid+"."+seed.Started;
                using(var group=ProcessGroup.Create(name))
                using(var process=Process.GetProcessById(seed.Pid))
                {
                    if(process.StartTime.ToUniversalTime().Ticks/10000!=seed.Started/10000) throw new IOException("The command server restarted during setup.");
                    group.Add(process);
                    if(group.NewlyCreated) group.KeepAliveIn(process);
                    var refreshed=Snapshot();
                    var members=group.ProcessIds();
                    if(Descendants(refreshed,seed).Any(n=>!IsConsoleHost(n) && !members.Contains(n.Pid))) throw new IOException("Existing command activity could not be adopted safely. Finish it before retrying setup.");
                }
                results.Add(new TrackedProcessGroup { Name=name,Account=profile.Id,SeedPid=seed.Pid,SeedStartedUtcTicks=seed.Started,AppPid=app.Pid,AppStartedUtcTicks=app.Started,ExecutionScope="external-exec-server-prototype" });
            }
            return results;
        }

        private static IEnumerable<ProcessNode> Descendants(List<ProcessNode> snapshot,ProcessNode seed)
        {
            var found=new HashSet<int> {seed.Pid};
            bool added;
            do
            {
                added=false;
                foreach(var node in snapshot)
                    if(!found.Contains(node.Pid) && found.Contains(node.Parent))
                    {
                        var parent=snapshot.FirstOrDefault(n=>n.Pid==node.Parent);
                        if(parent!=null && node.Started>=parent.Started) { found.Add(node.Pid); added=true; }
                    }
            }while(added);
            return snapshot.Where(n=>n.Pid!=seed.Pid && found.Contains(n.Pid));
        }

        private static bool IsConsoleHost(ProcessNode node) { return String.Equals(node.Name,"conhost.exe",StringComparison.OrdinalIgnoreCase); }

        public static void VerifyCoverage(Profile profile,List<TrackedProcessGroup> records)
        {
            if(records.Count==0 || records.Any(r=>r.Account!=profile.Id)) throw new IOException("Enable checkout protection for this profile in Codex Dock before starting work.");
            if(records.Any(r=>r.ExecutionScope!="validated-local-command-backend")) throw new IOException("The installed local command path has not passed tracking validation. Checkout handoff remains disabled.");
            foreach(var record in records)
            {
                // WMI is used at setup and handoff, not on every tool call.
                // PID plus creation time prevents treating a reused PID as the
                // original server after a crash.
                using(var app=Process.GetProcessById(record.AppPid))
                using(var seed=Process.GetProcessById(record.SeedPid))
                using(var group=ProcessGroup.Open(record.Name))
                {
                    if(app.StartTime.ToUniversalTime().Ticks/10000!=record.AppStartedUtcTicks/10000 || seed.StartTime.ToUniversalTime().Ticks/10000!=record.SeedStartedUtcTicks/10000)
                        throw new IOException("The profile process restarted. Reconcile task tracking in Codex Dock before starting work.");
                    if(!group.ProcessIds().Contains(record.SeedPid)) throw new IOException("The task process group lost its command server. Ownership remains unchanged.");
                }
            }
        }

        public static bool VerifyIdle(Profile profile,List<TrackedProcessGroup> records)
        {
            if(records.Count==0 || records.Any(r=>r.Account!=profile.Id)) return false;
            if(records.Any(r=>r.ExecutionScope!="validated-local-command-backend")) return false;
            var mains=DesktopRuntime.Inventory().Where(i=>DesktopRuntime.Matches(profile,i)).ToList();
            if(mains.Count!=1) return false;
            var snapshot=Snapshot();
            var liveSeeds=snapshot.Where(n=>n.Parent==mains[0].Pid && n.ExecServer).ToList();
            if(liveSeeds.Count!=1 || liveSeeds.Any(n=>!records.Any(r=>r.SeedPid==n.Pid && r.SeedStartedUtcTicks==n.Started))) return false;
            foreach(var record in records)
            {
                var seed=snapshot.SingleOrDefault(n=>n.Pid==record.SeedPid && n.Started==record.SeedStartedUtcTicks);
                if(seed==null) return false; // A lost group is uncertainty, not idleness.
                using(var group=ProcessGroup.Open(record.Name))
                {
                    var members=group.ProcessIds();
                    if(!members.Contains(seed.Pid)) return false;
                    foreach(var id in members.Where(id=>id!=seed.Pid))
                    {
                        var node=snapshot.SingleOrDefault(n=>n.Pid==id);
                        if(node==null || !IsConsoleHost(node)) return false;
                    }
                    // Recheck the kernel membership after reading process
                    // metadata. Do not lose a child that forked and outlived its parent.
                    if(!new HashSet<int>(members).SetEquals(group.ProcessIds())) return false;
                }
            }
            return true;
        }
    }
}
