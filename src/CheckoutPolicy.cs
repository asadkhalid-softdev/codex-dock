using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace CodexDock
{
    // Domain policy only. Desktop hook wiring and process reconciliation must
    // pass integration checks before the UI can offer checkout handoff.
    public sealed class CheckoutLease
    {
        public string Root { get; set; }
        public string Owner { get; set; }
        public string PendingTarget { get; set; }
        public List<string> Turns { get; set; }
        public List<string> Tools { get; set; }
        public List<string> Children { get; set; }
        public bool Uncertain { get; set; }
        public CheckoutLease()
        { Turns = new List<string>(); Tools = new List<string>(); Children = new List<string>(); }
    }

    internal static class CheckoutPolicy
    {
        public static string ResolveRoot(string workingDirectory)
        {
            var cwd = Native.CanonicalDirectory(workingDirectory);
            var start = new ProcessStartInfo("git.exe", "-C " + DesktopRuntime.Quote(cwd) + " rev-parse --show-toplevel")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(5000)) throw new IOException("Git did not establish checkout identity in time.");
                var root = output.GetAwaiter().GetResult().Trim();
                var detail = error.GetAwaiter().GetResult();
                if (process.ExitCode == 0) return Native.CanonicalDirectory(root);
                // A missing/unreadable Git executable or a dubious/unreadable
                // repository is not evidence that the folder is an ordinary one.
                if (detail.IndexOf("not a git repository",StringComparison.OrdinalIgnoreCase) >= 0) return cwd;
                throw new IOException("Cannot establish checkout identity. Resolve the Git error before starting work.");
            }
        }

        public static bool Overlaps(string a,string b)
        {
            // Inputs are canonical physical directories including the final
            // separator, so foo and foobar remain independent.
            return a.StartsWith(b,StringComparison.OrdinalIgnoreCase) || b.StartsWith(a,StringComparison.OrdinalIgnoreCase);
        }

        public static CheckoutLease Start(List<CheckoutLease> leases,string physicalRoot,string account,string turn)
        {
            if (String.IsNullOrEmpty(account) || String.IsNullOrEmpty(turn)) throw new ArgumentException("Account and turn identities are required.");
            var overlaps = leases.Where(l=>Overlaps(l.Root,physicalRoot)).ToList();
            if (overlaps.Any(l=>l.Owner!=account)) throw new InvalidOperationException("Another account owns this checkout. Request a handoff after its work stops, or use a separate worktree.");
            if (overlaps.Any(l=>l.PendingTarget!=null)) throw new InvalidOperationException("This checkout is waiting for handoff. Finish the current work before starting another chat turn.");
            if (overlaps.Any(l=>l.Uncertain)) throw new InvalidOperationException("Checkout activity needs reconciliation before another turn can start.");
            var exact = overlaps.SingleOrDefault(l=>String.Equals(l.Root,physicalRoot,StringComparison.OrdinalIgnoreCase));
            if(exact==null) { exact = new CheckoutLease { Root = physicalRoot,Owner = account }; leases.Add(exact); }
            if(!exact.Turns.Contains(turn)) exact.Turns.Add(turn); return exact;
        }

        public static void RequestHandoff(List<CheckoutLease> leases,string root,string owner,string target)
        {
            if (String.IsNullOrEmpty(target) || owner==target) throw new ArgumentException("Choose a different account.");
            var group = leases.Where(l=>Overlaps(l.Root,root)).ToList();
            if (group.Count==0 || group.Any(l=>l.Owner!=owner)) throw new InvalidOperationException("The requesting account does not own all overlapping folders.");
            if (group.Any(l=>l.PendingTarget!=null && l.PendingTarget!=target)) throw new InvalidOperationException("Another handoff is already pending.");
            foreach(var lease in group) lease.PendingTarget = target;
        }

        public static void CancelHandoff(List<CheckoutLease> leases,string root,string owner)
        {
            var group = leases.Where(l=>Overlaps(l.Root,root)).ToList();
            if (group.Count==0 || group.Any(l=>l.Owner!=owner)) throw new InvalidOperationException("Only the owner can cancel this handoff.");
            foreach(var lease in group) lease.PendingTarget = null;
        }

        public static void CompleteHandoff(List<CheckoutLease> leases,string root,string target,bool processesVerifiedIdle)
        {
            var group = leases.Where(l=>Overlaps(l.Root,root)).ToList();
            if (group.Count==0 || group.Any(l=>l.PendingTarget!=target)) throw new InvalidOperationException("No matching explicit handoff is pending.");
            if (!processesVerifiedIdle || group.Any(l=>l.Uncertain || l.Turns.Count>0 || l.Tools.Count>0 || l.Children.Count>0))
                throw new InvalidOperationException("Work or unverified activity still exists. The checkout remains with its current owner.");
            // Persist the entire transaction under one coordinator lock. There
            // must never be an observable interval with no owner.
            foreach(var lease in group) { lease.Owner = target; lease.PendingTarget = null; }
        }
    }
}
