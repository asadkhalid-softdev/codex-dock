using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CodexDock
{
    // Development qualification only. These values must come from the exact
    // native launch observed before selecting a relay. Never infer them from
    // a generic override or use this record as ownership/idle evidence.
    internal sealed class DesktopRelayBootstrap
    {
        public int Schema {get;set;}
        public bool QualificationOnly {get;set;}
        public string NativeCore {get;set;}
        public string NativeCoreHash {get;set;}
        public string[] FrontendArguments {get;set;}
        public string[] NativeBootstrapArguments {get;set;}
        public Dictionary<string,string> InheritedEnvironment {get;set;}
        public Dictionary<string,string> NativeEnvironment {get;set;}

        private static bool Argument(string value)
        {return value!=null && value.Length<=32768 && !value.Contains("\0");}
        private static bool GitName(string name)
        {int index;return name=="GIT_CONFIG_COUNT" || ((name.StartsWith("GIT_CONFIG_KEY_",StringComparison.Ordinal) || name.StartsWith("GIT_CONFIG_VALUE_",StringComparison.Ordinal)) && Int32.TryParse(name.Substring(name.StartsWith("GIT_CONFIG_KEY_",StringComparison.Ordinal) ? 15 : 17),out index) && index>=0 && index<256);}
        private static bool EnvironmentName(string name)
        {return name=="CODEX_MCP_NODE_PATH" || GitName(name);}
        private string NativePath(string path,string relayPath,bool required)
        {
            // The pinned host appends the selected executable's directory.
            // Preserve all preceding entries and append the real core directory
            // only if it was not already present, matching that host operation.
            if(path==null || !String.Equals(path.Split(';').Last(),Path.GetDirectoryName(relayPath),StringComparison.OrdinalIgnoreCase))
            {if(required) throw new IOException("The Desktop override PATH suffix is not the qualified launch shape.");return path;}
            var split=path.LastIndexOf(';');var inherited=split<0 ? "" : path.Substring(0,split);var native=Path.GetDirectoryName(NativeCore);
            return inherited.Split(';').Contains(native) ? inherited : inherited+(inherited.Length==0 ? "" : ";")+native;
        }
        private static int GitCount(Dictionary<string,string> values)
        {
            string raw;int count=0;
            var present=values.TryGetValue("GIT_CONFIG_COUNT",out raw);
            if(present && (!Int32.TryParse(raw,out count) || count<0 || count>255 || raw!=count.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                throw new IOException("Invalid native Git bootstrap count.");
            var expected=new HashSet<string>(StringComparer.Ordinal);
            if(present) expected.Add("GIT_CONFIG_COUNT");
            for(var i=0;i<count;i++) {expected.Add("GIT_CONFIG_KEY_"+i);expected.Add("GIT_CONFIG_VALUE_"+i);}
            if(!expected.SetEquals(values.Keys.Where(GitName))) throw new IOException("Incomplete native Git bootstrap entries.");
            return count;
        }
        private void Validate()
        {
            if(Schema!=1 || !QualificationOnly || String.IsNullOrEmpty(NativeCore) || !Path.IsPathRooted(NativeCore) || NativeCoreHash!=RuntimeCompatibility.CoreHash ||
                FrontendArguments==null || NativeBootstrapArguments==null || FrontendArguments.Length>256 || NativeBootstrapArguments.Length>64 ||
                FrontendArguments.Length+NativeBootstrapArguments.Length==0 || !FrontendArguments.Concat(NativeBootstrapArguments).All(Argument) ||
                InheritedEnvironment==null || NativeEnvironment==null || InheritedEnvironment.Count>520 || NativeEnvironment.Count>520 ||
                InheritedEnvironment.Concat(NativeEnvironment).Any(p=>!EnvironmentName(p.Key) || !Argument(p.Value)) ||
                !new HashSet<string>(InheritedEnvironment.Keys,StringComparer.Ordinal).SetEquals(NativeEnvironment.Keys.Where(k=>!GitName(k)).Concat(InheritedEnvironment.Keys.Where(GitName))))
                throw new IOException("The native Desktop bootstrap reference is incomplete or unsupported.");
            if(FrontendArguments.Count(a=>a=="app-server")!=1) throw new IOException("Only the observed native app-server launch can use this adapter.");
            var inheritedCount=GitCount(InheritedEnvironment);var nativeCount=GitCount(NativeEnvironment);
            if(nativeCount<inheritedCount || Enumerable.Range(0,inheritedCount).Any(i=>
                InheritedEnvironment["GIT_CONFIG_KEY_"+i]!=NativeEnvironment["GIT_CONFIG_KEY_"+i] || InheritedEnvironment["GIT_CONFIG_VALUE_"+i]!=NativeEnvironment["GIT_CONFIG_VALUE_"+i]))
                throw new IOException("A native bootstrap reference cannot replace inherited Git configuration.");
            // These are the only arguments the pinned Desktop omits for a
            // custom core. Config, policy, approvals and model flags are never
            // synthesized or accepted as missing bootstrap arguments.
            for(var i=0;i<NativeBootstrapArguments.Length;)
            {
                var kind=NativeBootstrapArguments[i++];
                var count=kind=="--plugin-mcp-launch-cwd" ? 3 : kind=="--mcp-launch-cwd" ? 3 : -1;
                if(count<0 || i+count>NativeBootstrapArguments.Length) throw new IOException("Unsupported omitted Desktop bootstrap argument.");
                for(var field=0;field<count;field++) if(String.IsNullOrWhiteSpace(NativeBootstrapArguments[i+field]) || NativeBootstrapArguments[i+field].StartsWith("-",StringComparison.Ordinal)) throw new IOException("Incomplete native MCP bootstrap.");
                if(!Path.IsPathRooted(NativeBootstrapArguments[i+count-1])) throw new IOException("Native MCP bootstrap needs its original absolute launch directory.");
                if(kind=="--mcp-launch-cwd" && !Path.IsPathRooted(NativeBootstrapArguments[i+1])) throw new IOException("Native MCP bootstrap needs its original executable.");
                i+=count;
            }
        }
        internal void ValidateHome(string home)
        {
            Validate();
            for(var i=0;i<NativeBootstrapArguments.Length;i+=4)
                if(!String.Equals(Path.GetFullPath(NativeBootstrapArguments[i+3]),Path.GetFullPath(home),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Native MCP bootstrap points at another account home.");
        }

        internal ProcessStartInfo Prepare(string[] received,string relayPath,IDictionary<string,string> environment,Func<string,string> hash)
        {
            Validate();
            if(received==null || !received.SequenceEqual(FrontendArguments) || hash==null || hash(NativeCore)!=NativeCoreHash)
                throw new IOException("The Desktop/core launch changed. Relay qualification must be reviewed again.");
            if(environment==null || !Path.IsPathRooted(relayPath)) throw new IOException("The relay bootstrap environment is unavailable.");
            // This adapter qualifies the observed unpackaged path only. It
            // never manufactures the registration/package flags Desktop strips.
            foreach(var key in new[]{"CODEX_WINDOWS_REGISTERED_CORE","CODEX_WINDOWS_SANDBOX_PACKAGE_FAMILY"})
            {string value;if(environment.TryGetValue(key,out value) && !String.IsNullOrEmpty(value)) throw new IOException("Registered-package relay startup is not qualified.");}
            foreach(var key in environment.Keys.Union(InheritedEnvironment.Keys).Where(k=>EnvironmentName(k) && !GitName(k)))
            {
                string actual,expected;
                if(environment.TryGetValue(key,out actual)!=InheritedEnvironment.TryGetValue(key,out expected) || actual!=expected)
                    throw new IOException("The native launch environment changed. No backend was started.");
            }
            foreach(var key in new[]{"CODEX_CLI_PATH","CODEX_APP_RUNTIME_CLI_PATH"})
            {string value;if(environment.TryGetValue(key,out value) && !String.IsNullOrEmpty(value) && !String.Equals(value,relayPath,StringComparison.OrdinalIgnoreCase)) throw new IOException("Unexpected nested core override.");}
            // Read the current launch PATH, never a post-start core snapshot:
            // the core adds temporary arg0/runtime directories after startup.
            // The pinned host appends the selected executable's directory.
            string path;
            if(!environment.TryGetValue("PATH",out path)) throw new IOException("The Desktop override PATH is unavailable.");
            var nativePath=NativePath(path,relayPath,true);
            var start=new ProcessStartInfo(NativeCore,String.Join(" ",FrontendArguments.Concat(NativeBootstrapArguments).Select(DesktopRuntime.Quote)));
            start.EnvironmentVariables.Clear();
            foreach(var pair in environment) start.EnvironmentVariables[pair.Key]=pair.Value;
            foreach(var pair in NativeEnvironment.Where(p=>!GitName(p.Key))) start.EnvironmentVariables[pair.Key]=pair.Value;
            // Dock may itself have been launched from a native command, adding
            // another valid inherited Git prefix. Append only the observed
            // native additions to the current prefix, just as Desktop does.
            var actualGit=environment.Where(p=>GitName(p.Key)).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
            var actualCount=GitCount(actualGit);var inheritedCount=GitCount(InheritedEnvironment);var nativeCount=GitCount(NativeEnvironment);
            var additions=nativeCount-inheritedCount;
            if(actualCount+additions>255) throw new IOException("Native Git bootstrap exceeds its supported size.");
            for(var i=0;i<additions;i++)
            {
                start.EnvironmentVariables["GIT_CONFIG_KEY_"+(actualCount+i)]=NativeEnvironment["GIT_CONFIG_KEY_"+(inheritedCount+i)];
                start.EnvironmentVariables["GIT_CONFIG_VALUE_"+(actualCount+i)]=NativeEnvironment["GIT_CONFIG_VALUE_"+(inheritedCount+i)];
            }
            if(actualGit.ContainsKey("GIT_CONFIG_COUNT") || additions>0) start.EnvironmentVariables["GIT_CONFIG_COUNT"]=(actualCount+additions).ToString(System.Globalization.CultureInfo.InvariantCulture);
            start.EnvironmentVariables.Remove("CODEX_CLI_PATH");
            start.EnvironmentVariables["CODEX_APP_RUNTIME_CLI_PATH"]=NativeCore;
            start.EnvironmentVariables["PATH"]=nativePath;
            return start;
        }

        internal bool IsStartupControl(string[] received)
        {
            if(received==null || FrontendArguments==null) return false;
            var marker=Array.IndexOf(FrontendArguments,"--analytics-default-enabled");
            if(marker<0 || received.Length<marker+4 || !received.Take(marker+1).SequenceEqual(FrontendArguments.Take(marker+1))) return false;
            var suffix=received.Skip(marker+1).ToArray();
            if((suffix.Length!=3 && suffix.Length!=4) || suffix[1]!="--startup-client-info" ||
                (suffix[0]!="--print-startup-config" && suffix[0]!="--startup-oauth") ||
                (suffix.Length==4 && (suffix[0]!="--print-startup-config" || suffix[3]!="--startup-sign-out"))) return false;
            try
            {
                var info=new JavaScriptSerializer {MaxJsonLength=4096}.Deserialize<Dictionary<string,object>>(suffix[2]);object name,title,version;
                return info!=null && info.Count==3 && info.TryGetValue("name",out name) && Equals(name,"codex_desktop") &&
                    info.TryGetValue("title",out title) && Equals(title,"Codex Desktop") && info.TryGetValue("version",out version) &&
                    version is string && !String.IsNullOrWhiteSpace((string)version) && ((string)version).Length<128 && !((string)version).Any(Char.IsControl);
            }
            catch(ArgumentException) {return false;}catch(InvalidOperationException) {return false;}
        }
        internal ProcessStartInfo PrepareStartupControl(string[] received,string relayPath,IDictionary<string,string> environment,Func<string,string> hash)
        {
            if(!IsStartupControl(received)) throw new IOException("Unverified native policy-bootstrap invocation.");
            return ForwardUnobserved(received,relayPath,environment,hash);
        }
        internal ProcessStartInfo PrepareAuxiliary(string[] received,string relayPath,IDictionary<string,string> environment,Func<string,string> hash)
        {
            if(received==null || received.Contains("app-server")) throw new IOException("Unverified auxiliary native CLI launch.");
            return ForwardUnobserved(received,relayPath,environment,hash);
        }
        private ProcessStartInfo ForwardUnobserved(string[] received,string relayPath,IDictionary<string,string> environment,Func<string,string> hash)
        {
            Validate();
            if(received==null || received.Length>256 || !received.All(Argument) ||
                hash==null || hash(NativeCore)!=NativeCoreHash || environment==null || !Path.IsPathRooted(relayPath))
                throw new IOException("Unverified auxiliary native CLI launch.");
            foreach(var key in new[]{"CODEX_WINDOWS_REGISTERED_CORE","CODEX_WINDOWS_SANDBOX_PACKAGE_FAMILY"})
            {string value;if(environment.TryGetValue(key,out value) && !String.IsNullOrEmpty(value)) throw new IOException("Registered-package relay startup is not qualified.");}
            // Policy bootstrap, login/status/version and credentials keep their
            // own arguments and environment. MCP additions and observation apply
            // only to the exact normal app-server path above.
            var start=new ProcessStartInfo(NativeCore,String.Join(" ",received.Select(DesktopRuntime.Quote)));
            start.EnvironmentVariables.Clear();
            foreach(var pair in environment) start.EnvironmentVariables[pair.Key]=pair.Value;
            start.EnvironmentVariables.Remove("CODEX_CLI_PATH");
            start.EnvironmentVariables["CODEX_APP_RUNTIME_CLI_PATH"]=NativeCore;
            string path;
            if(environment.TryGetValue("PATH",out path)) start.EnvironmentVariables["PATH"]=NativePath(path,relayPath,false);
            return start;
        }
    }
}
