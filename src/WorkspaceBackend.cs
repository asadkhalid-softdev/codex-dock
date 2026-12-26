using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace CodexDock
{
    internal sealed class WorkspaceBackend
    {
        private sealed class ProcessRow
        {
            public int Pid;
            public int Parent;
            public string Command;
            public string Name;
        }

        internal int Pid;
        internal long Birth;
        internal long StartedAtSeconds { get { return (Birth - 621355968000000000L) / TimeSpan.TicksPerSecond; } }
        internal bool IsAlive { get { return Birth > 0 && Native.ProcessAlive(Pid, Birth); } }

        internal static Dictionary<int, WorkspaceBackend> Find(IList<DesktopInstance> desktops)
        {
            var result = new Dictionary<int, WorkspaceBackend>();
            if (desktops.Count == 0) return result;
            var known = new Dictionary<int, ProcessRow>();
            using (var search = new ManagementObjectSearcher("SELECT Name,ProcessId,ParentProcessId,CommandLine FROM Win32_Process WHERE Name='ChatGPT.exe' OR Name='codex.exe'"))
            using (var records = search.Get())
                foreach (ManagementObject item in records)
                    using (item)
                    {
                        var pid = Convert.ToInt32(item["ProcessId"]);
                        known[pid] = new ProcessRow { Pid = pid, Parent = Convert.ToInt32(item["ParentProcessId"]),
                            Command = Convert.ToString(item["CommandLine"]), Name = Convert.ToString(item["Name"]) };
                    }
            var roots = desktops.ToDictionary(d => d.Pid);
            var found = new Dictionary<int, List<WorkspaceBackend>>();
            foreach (var row in known.Values.Where(p => String.Equals(p.Name, "codex.exe", StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(p.Command, @"(?:^|\s)app-server(?:\s|$)") && !Regex.IsMatch(p.Command, @"\bapp-server\s+(?:generate-json-schema|generate-ts|daemon|proxy)\b")))
            {
                var birth = Native.ProcessStartedUtcTicks(row.Pid);
                var childBirth = birth;
                var next = row;
                var seen = new HashSet<int>();
                while (childBirth > 0 && seen.Add(next.Pid))
                {
                    DesktopInstance desktop;
                    if (roots.TryGetValue(next.Parent, out desktop))
                    {
                        if (desktop.Birth <= childBirth && Native.ProcessAlive(desktop.Pid, desktop.Birth) && Native.ProcessAlive(row.Pid, birth))
                        {
                            List<WorkspaceBackend> candidates;
                            if (!found.TryGetValue(desktop.Pid, out candidates)) found[desktop.Pid] = candidates = new List<WorkspaceBackend>();
                            candidates.Add(new WorkspaceBackend { Pid = row.Pid, Birth = birth });
                        }
                        break;
                    }
                    if (!known.TryGetValue(next.Parent, out next) || !String.Equals(next.Name, "ChatGPT.exe", StringComparison.OrdinalIgnoreCase)) break;
                    var parentBirth = Native.ProcessStartedUtcTicks(next.Pid);
                    if (parentBirth > childBirth) break;
                    childBirth = parentBirth;
                }
            }
            foreach (var pair in found.Where(p => p.Value.Count == 1)) result.Add(pair.Key, pair.Value[0]);
            return result;
        }
    }
}
