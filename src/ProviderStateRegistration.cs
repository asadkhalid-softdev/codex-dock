using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace CodexDock
{
    public sealed class ProviderStateRegistration
    {
        public string Account {get;set;}
        public string Provider {get;set;}
        public string Generation {get;set;}
        public string Root {get;set;}
        public string OwnerSid {get;set;}
        public string RestrictingSid {get;set;}
        public string Phase {get;set;}
        public string DirectoryIdentity {get;set;}
        internal ProviderStateRegistration Copy() {return (ProviderStateRegistration)MemberwiseClone();}
        internal bool Same(ProviderStateRegistration other)
        {
            return other!=null && Account==other.Account && Provider==other.Provider && Generation==other.Generation && Root==other.Root &&
                OwnerSid==other.OwnerSid && RestrictingSid==other.RestrictingSid && Phase==other.Phase && DirectoryIdentity==other.DirectoryIdentity;
        }
    }

    // Namespace registration only. It never grants a process exemption or
    // establishes native harness/provider idleness. Schema 7 is used only
    // after a registration exists, so old helpers cannot drop reservations.
    internal static class ProviderStatePolicy
    {
        internal const string Provider="creative-production-0.1.25";
        private static bool Identifier(string text)
        {return text!=null && Regex.IsMatch(text,@"\A[a-zA-Z0-9_-]{1,64}\z");}
        internal static bool Valid(ProviderStateRegistration value)
        {
            Guid generation;
            if(value==null || !Identifier(value.Account) || value.Provider!=Provider || !Guid.TryParseExact(value.Generation,"N",out generation) ||
                String.IsNullOrEmpty(value.Root) || !Path.IsPathRooted(value.Root) || value.Root.Length>240 || !value.Root.EndsWith("\\",StringComparison.Ordinal) ||
                value.Root.Length<4 || value.Root[1]!=':' || !Char.IsLetter(value.Root[0]) ||
                value.Root.Any(Char.IsControl) || (value.Phase!="preparing" && value.Phase!="ready") ||
                !Regex.IsMatch(value.RestrictingSid ?? "",@"\AS-1-5-21-\d+-\d+-\d+-\d+\z") || String.IsNullOrEmpty(value.OwnerSid)) return false;
            try
            {
                if(new SecurityIdentifier(value.RestrictingSid).Value!=value.RestrictingSid || new SecurityIdentifier(value.OwnerSid).Value!=value.OwnerSid || value.OwnerSid==value.RestrictingSid) return false;
                var expected=Path.Combine(value.Account,value.Generation,"state")+"\\";
                if(!value.Root.EndsWith("\\provider-state\\"+expected,StringComparison.Ordinal)) return false;
                if(!String.Equals(Path.GetFullPath(value.Root),value.Root,StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch(ArgumentException) {return false;}
            return value.Phase=="preparing" ? value.DirectoryIdentity==null : Regex.IsMatch(value.DirectoryIdentity ?? "",@"\A[0-9a-f]{8}:[0-9a-f]{16}\z");
        }
        internal static bool ValidSet(List<ProviderStateRegistration> values,List<CheckoutLease> leases,int schema)
        {
            return values!=null && values.Count<=ProfileLimits.Maximum && (schema>=7 || values.Count==0) && (schema<7 || values.Count>0) && values.All(Valid) &&
                values.Select(v=>v.Account).Distinct(StringComparer.OrdinalIgnoreCase).Count()==values.Count &&
                values.Select(v=>v.RestrictingSid).Distinct().Count()==values.Count && values.Select(v=>v.Generation).Distinct().Count()==values.Count &&
                !values.Any(v=>values.Any(o=>!Object.ReferenceEquals(v,o) && CheckoutPolicy.Overlaps(v.Root,o.Root))) &&
                !values.Any(v=>leases.Any(l=>l!=null && l.Root!=null && CheckoutPolicy.Overlaps(v.Root,l.Root)));
        }
        internal static void RequireProject(OwnershipState state,string physicalRoot)
        {
            foreach(var value in state.ProviderStates)
            {
                // Re-resolve the reserved namespace too. A changed/missing
                // ready object never silently supplies a different state root.
                var current=ProfileIsolation.PlannedDirectory(value.Root);
                if(!String.Equals(current,value.Root,StringComparison.OrdinalIgnoreCase)) throw new IOException("A registered provider state folder changed physical identity. New managed work is blocked pending repair.");
                if(CheckoutPolicy.Overlaps(current,physicalRoot)) throw new IOException("This folder overlaps Codex Dock provider state. Choose a separate checkout or working folder.");
            }
        }
        internal static ProviderStateRegistration New(string registryRoot,string account)
        {
            if(!Identifier(account)) throw new ArgumentException("A registered profile identity is required.");
            var generation=Guid.NewGuid().ToString("N");var bytes=Guid.NewGuid().ToByteArray();
            var value=new ProviderStateRegistration {Account=account,Provider=Provider,Generation=generation,Phase="preparing",
                Root=ProfileIsolation.PlannedDirectory(Path.Combine(registryRoot,"provider-state",account,generation,"state")),
                OwnerSid=WindowsIdentity.GetCurrent().User.Value,
                RestrictingSid="S-1-5-21-"+String.Join("-",Enumerable.Range(0,4).Select(i=>BitConverter.ToUInt32(bytes,i*4).ToString()))};
            if(!Valid(value)) throw new IOException("The provider state namespace is unsupported.");
            return value;
        }
    }
}
