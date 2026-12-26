using System;
using System.Collections.Generic;
using System.Linq;

namespace CodexDock
{
    internal sealed class HarnessProviderObservation
    {
        public string Name {get;set;}
        public string ThreadId {get;set;}
        public string EnvironmentId {get;set;}
        public string Status {get;set;}
        public int Attempt {get;set;}
        public bool SawStarting {get;set;}
        public long Sequence {get;set;}
        internal HarnessProviderObservation Copy() {return (HarnessProviderObservation)MemberwiseClone();}
    }

    // Called only under HarnessActivity's lock from the native stream. Records
    // observed startup states, not provider idleness or a complete inventory.
    // In particular, even every observed entry being ready does not prove that
    // no lazy server can start later, or that background provider work finished.
    internal sealed class HarnessProviderStartup
    {
        private readonly Dictionary<string,HarnessProviderObservation> entries=new Dictionary<string,HarnessProviderObservation>();
        private static string Field(Dictionary<string,object> input,string key,bool optional=false)
        {
            object raw;
            if(input==null) throw new FormatException("Missing provider startup metadata.");
            if(!input.TryGetValue(key,out raw) || raw==null) {if(optional) return null;throw new FormatException("Missing provider startup identity.");}
            var value=raw as string;
            if(String.IsNullOrEmpty(value) || value.Length>256 || value.Contains("|") || value.Any(Char.IsControl)) throw new FormatException("Invalid provider startup identity.");
            return value;
        }
        public void Observe(Dictionary<string,object> input,long sequence)
        {
            var name=Field(input,"name");var thread=Field(input,"threadId",true);var environment=Field(input,"environmentId",true);var status=Field(input,"status");
            if(!new[]{"starting","ready","failed","cancelled"}.Contains(status)) throw new FormatException("Unsupported provider startup state.");
            var key=(thread ?? "")+"|"+(environment ?? "")+"|"+name;
            HarnessProviderObservation previous;
            if(!entries.TryGetValue(key,out previous))
            {
                if(entries.Count>=1024) throw new FormatException("Excessive provider startup metadata.");
                previous=new HarnessProviderObservation {Name=name,ThreadId=thread,EnvironmentId=environment};entries.Add(key,previous);
            }
            // A restart is a new attempt; a repeated starting notification is
            // not. A ready-only observation never invents a starting receipt.
            if(status=="starting" && previous.Status!="starting") {previous.Attempt++;previous.SawStarting=true;}
            previous.Status=status;previous.Sequence=sequence;
        }
        public HarnessProviderObservation[] Read()
        {return entries.OrderBy(e=>e.Key,StringComparer.Ordinal).Select(e=>e.Value.Copy()).ToArray();}
    }
}
