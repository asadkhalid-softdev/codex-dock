using System;
using System.IO;
using System.Linq;

namespace CodexDock
{
    // A model/startup admission barrier, never an execution or approval ticket.
    // Only the authenticated, qualified relay path may reserve/bind these records.
    public sealed class HarnessTurnAdmission
    {
        public string Account {get;set;}
        public string Root {get;set;}
        public string RequestId {get;set;}
        public string ThreadId {get;set;}
        public string TurnId {get;set;}
        public string Kind {get;set;}
        public string CreatedThreadId {get;set;}
        public string ScopeGeneration {get;set;}
        public string RuntimeStamp {get;set;}
        public int ProfilePid {get;set;}
        public long ProfileBirth {get;set;}
        internal string BarrierKey {get {return "harness-admission:"+RequestId+"|pending";}}
        internal bool Creation {get {return Kind=="thread/start";}}
        internal bool Pending {get {return Creation ? CreatedThreadId==null : TurnId==null;}}
        internal static bool Identity(string value)
        {return !String.IsNullOrEmpty(value) && value.Length<=256 && !value.Contains("|") && !value.Any(Char.IsControl);}
        internal static bool Valid(HarnessTurnAdmission value)
        {
            Guid request,generation;
            return value!=null && Identity(value.Account) &&
                (value.Creation ? value.ThreadId==null && value.TurnId==null && (value.CreatedThreadId==null || Identity(value.CreatedThreadId)) :
                    value.Kind==null && value.CreatedThreadId==null && Identity(value.ThreadId)) &&
                (value.TurnId==null || Identity(value.TurnId)) &&
                Guid.TryParseExact(value.RequestId,"N",out request) && Guid.TryParseExact(value.ScopeGeneration,"N",out generation) &&
                value.Root!=null && Path.IsPathRooted(value.Root) && value.Root.EndsWith("\\") &&
                !String.IsNullOrEmpty(value.RuntimeStamp) && value.RuntimeStamp.Length<=512 && value.ProfilePid>0 && value.ProfileBirth>0;
        }
        internal HarnessTurnAdmission Copy()
        {return new HarnessTurnAdmission {Account=Account,Root=Root,RequestId=RequestId,ThreadId=ThreadId,TurnId=TurnId,Kind=Kind,CreatedThreadId=CreatedThreadId,
            ScopeGeneration=ScopeGeneration,RuntimeStamp=RuntimeStamp,ProfilePid=ProfilePid,ProfileBirth=ProfileBirth};}
        internal bool SameRequest(HarnessTurnAdmission other)
        {return other!=null && Account==other.Account && String.Equals(Root,other.Root,StringComparison.OrdinalIgnoreCase) &&
            RequestId==other.RequestId && ThreadId==other.ThreadId && Kind==other.Kind && ScopeGeneration==other.ScopeGeneration &&
            RuntimeStamp==other.RuntimeStamp && ProfilePid==other.ProfilePid && ProfileBirth==other.ProfileBirth;}
    }
}
