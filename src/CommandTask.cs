using System;

namespace CodexDock
{
    public sealed class CommandTask
    {
        internal const string EnrollmentProtocol="powershell-enrollment-v1";
        public string Id {get;set;}
        public string Account {get;set;}
        public string Root {get;set;}
        public string WorkingDirectory {get;set;}
        public string ToolKey {get;set;}
        public string CommandDigest {get;set;}
        public string State {get;set;}
        public TaskJobReference Reference {get;set;}
        public string Protocol {get;set;}
        public int BrokerPid {get;set;}
        public long BrokerStartedUtcTicks {get;set;}
        [System.Web.Script.Serialization.ScriptIgnore]
        public bool ProvedEmpty { get {return State=="empty" || State=="releasing" || State=="released";} }
        [System.Web.Script.Serialization.ScriptIgnore]
        public bool Resolved {get {return ProvedEmpty || State=="cancelled";} }

        internal static bool Valid(CommandTask task)
        {
            Guid id;
            if(task==null || !Guid.TryParseExact(task.Id,"N",out id) || String.IsNullOrEmpty(task.Account) ||
                String.IsNullOrEmpty(task.Root) || !System.IO.Path.IsPathRooted(task.Root) || !task.Root.EndsWith("\\") ||
                String.IsNullOrEmpty(task.WorkingDirectory) || !System.IO.Path.IsPathRooted(task.WorkingDirectory) || !task.WorkingDirectory.EndsWith("\\") ||
                !task.WorkingDirectory.StartsWith(task.Root,StringComparison.OrdinalIgnoreCase) || String.IsNullOrEmpty(task.ToolKey) ||
                task.CommandDigest==null || task.CommandDigest.Length!=64 || !System.Text.RegularExpressions.Regex.IsMatch(task.CommandDigest,"\\A[0-9a-f]{64}\\z")) return false;
            var identities=task.ToolKey.Split('|');
            if(identities.Length!=3 || Array.Exists(identities,String.IsNullOrEmpty)) return false;
            if(task.Protocol==null) {if(task.BrokerPid!=0 || task.BrokerStartedUtcTicks!=0) return false;}
            else if(task.Protocol!=EnrollmentProtocol || task.BrokerPid<=0 || task.BrokerStartedUtcTicks<=0) return false;
            if(task.State=="pending") return task.Reference==null;
            if(task.State=="cancelled") return task.Protocol==EnrollmentProtocol && task.Reference==null;
            return (task.State=="tracking" || task.ProvedEmpty) && TaskJobReference.Valid(task.Reference);
        }
    }

    public sealed class TaskJobReference
    {
        public int HolderPid {get;set;}
        public long HolderStartedUtcTicks {get;set;}
        public long Handle {get;set;}
        public int ShellPid {get;set;}
        public long ShellStartedUtcTicks {get;set;}
        internal static bool Valid(TaskJobReference value)
        {
            return value!=null && value.HolderPid>0 && value.HolderStartedUtcTicks>0 && value.Handle>0 &&
                value.ShellPid>0 && value.ShellStartedUtcTicks>0 && value.ShellPid!=value.HolderPid;
        }
    }
}
