using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CodexDock
{
    internal sealed class MachineLifetimeObservation
    {
        public string Source {get;set;}
        public string Installation {get;set;}
        public uint BootSequence {get;set;}
        public ulong UptimeMilliseconds {get;set;}
        internal MachineLifetimeObservation Copy()
        {return new MachineLifetimeObservation {Source=Source,Installation=Installation,BootSequence=BootSequence,UptimeMilliseconds=UptimeMilliseconds};}
    }
    internal sealed class MachineScopeWitness
    {
        public string Account {get;set;}
        public string Generation {get;set;}
        public string RuntimeStamp {get;set;}
        public string GroupName {get;set;}
        public MachineLifetimeObservation Before {get;set;}
        public MachineLifetimeObservation After {get;set;}
    }
    internal sealed class MachineLifetimeState
    {
        public int Schema {get;set;}
        public List<MachineScopeWitness> Scopes {get;set;}
        public MachineLifetimeState() {Schema=1;Scopes=new List<MachineScopeWitness>();}
    }

    // Evidence only. A scope observed on an earlier boot can be known to have
    // no surviving local processes after a verified restart boundary. This
    // never declares a model/tool complete or changes checkout ownership.
    internal sealed class MachineLifetimeWitness
    {
        private readonly AtomicJsonFile<MachineLifetimeState> journal;
        private readonly Func<MachineLifetimeObservation> observe;
        public string Diagnostic {get;private set;}
        public MachineLifetimeWitness(string root,Func<MachineLifetimeObservation> observe=null)
        {
            journal=new AtomicJsonFile<MachineLifetimeState>(Path.Combine(root,"machine-lifetimes.json"),Valid);
            this.observe=observe ?? NativeMachineLifetime.Read;
        }
        internal static bool ValidObservation(MachineLifetimeObservation value)
        {return value!=null && value.Source==NativeMachineLifetime.Source && value.Installation!=null && value.Installation.Length==64 &&
            value.Installation.All(c=>c>='0' && c<='9' || c>='a' && c<='f') && value.BootSequence>0 && value.UptimeMilliseconds<=(ulong)Int64.MaxValue;}
        internal static bool Restarted(MachineLifetimeObservation before,MachineLifetimeObservation after)
        {
            return ValidObservation(before) && ValidObservation(after) && before.Installation==after.Installation &&
                after.BootSequence>before.BootSequence && after.UptimeMilliseconds<before.UptimeMilliseconds;
        }
        private static bool Text(string value)
        {return !String.IsNullOrWhiteSpace(value) && value.Length<=512 && !value.Any(Char.IsControl);}
        private static bool Identity(MachineScopeWitness value)
        {Guid generation;return value!=null && Text(value.Account) && Text(value.RuntimeStamp) && Text(value.GroupName) &&
            Guid.TryParseExact(value.Generation,"N",out generation);}
        private static bool Valid(MachineLifetimeState state)
        {return state!=null && state.Schema==1 && state.Scopes!=null && state.Scopes.Count<=4096 &&
            state.Scopes.Select(s=>s==null ? null : s.Generation).Distinct().Count()==state.Scopes.Count &&
            state.Scopes.All(s=>Identity(s) && ValidObservation(s.Before) && (s.After==null || Restarted(s.Before,s.After)));}
        private static bool Matches(MachineScopeWitness value,NativeFenceRecord scope)
        {return value.Account==scope.ProfileId && value.Generation==scope.Generation && value.RuntimeStamp==scope.RuntimeStamp && value.GroupName==scope.GroupName;}
        public void Observe(IEnumerable<NativeFenceRecord> scopes)
        {
            try
            {
                var captured=scopes.Select(s=>new MachineScopeWitness {Account=s.ProfileId,Generation=s.Generation,RuntimeStamp=s.RuntimeStamp,GroupName=s.GroupName}).ToArray();
                if(captured.Length>4096 || captured.Any(s=>!Identity(s)) || captured.Select(s=>s.Generation).Distinct().Count()!=captured.Length)
                    throw new IOException("Native lifetime identities are unavailable for a restart witness.");
                // Every writer samples inside this file's cross-process lock.
                // Older samples cannot overtake newer ones and impersonate a
                // reset. Native callers consistently hold their journal first.
                journal.Update(state=>{
                    var current=observe();
                    if(!ValidObservation(current)) throw new IOException("Windows restart evidence is unavailable.");
                    var recorded=state.Scopes.ToDictionary(s=>s.Generation);
                    foreach(var scope in captured)
                    {
                        MachineScopeWitness existing;recorded.TryGetValue(scope.Generation,out existing);
                        if(existing==null)
                        {scope.Before=current.Copy();state.Scopes.Add(scope);continue;}
                        if(existing.Account!=scope.Account || existing.RuntimeStamp!=scope.RuntimeStamp || existing.GroupName!=scope.GroupName)
                            throw new IOException("A recorded native lifetime changed identity.");
                        if(existing.After!=null) continue; // An ended process lifetime cannot reopen.
                        if(Restarted(existing.Before,current)) existing.After=current.Copy();
                        else if(existing.Before.Installation==current.Installation &&
                            current.BootSequence>=existing.Before.BootSequence && current.UptimeMilliseconds>=existing.Before.UptimeMilliseconds)
                            existing.Before=current.Copy();
                        // Changed machine, regressed boot sequence or uptime
                        // without a new boot remains unknown, never completed.
                    }
                    return true;
                });
                Diagnostic=null;
            }
            catch(Exception) {Diagnostic="Windows restart evidence is unavailable. Historical process ownership is preserved.";}
        }
        public bool Ended(NativeFenceRecord scope)
        {return ReadEnded()(scope);}
        public Func<NativeFenceRecord,bool> ReadEnded()
        {
            try
            {
                var ended=journal.Update(state=>state.Scopes.Where(s=>s.After!=null).ToDictionary(s=>s.Generation));
                return scope=>{MachineScopeWitness value;return scope!=null && scope.Generation!=null && ended.TryGetValue(scope.Generation,out value) && Matches(value,scope);};
            }
            catch(Exception) {Diagnostic="Saved Windows restart evidence is unavailable. Historical process ownership is preserved.";return scope=>false;}
        }
    }

    // The WDK documents BootId as a boot-attempt sequence. Its shared-page
    // layout is qualified here only for this native x64 Windows build. The
    // separate Win32 64-bit uptime must also reset; sleep/hibernate elapsed
    // time and a companion restart cannot provide that boundary.
    internal static class NativeMachineLifetime
    {
        internal const string Source="Windows-x64-10.0.26300-BootId-GetTickCount64-v1";
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct Version
        {public uint Size,Major,Minor,Build,Platform;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string ServicePack;}
        [DllImport("ntdll.dll",CharSet=CharSet.Unicode)] private static extern int RtlGetVersion(ref Version version);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool ReadProcessMemory(IntPtr process,IntPtr address,byte[] buffer,UIntPtr size,out UIntPtr read);
        private static byte[] Read(long address,int count)
        {
            var bytes=new byte[count];UIntPtr read;
            if(!ReadProcessMemory(GetCurrentProcess(),new IntPtr(address),bytes,new UIntPtr((uint)count),out read) || read.ToUInt64()!=(ulong)count)
                throw new IOException("Windows shared boot metadata is unavailable.");
            return bytes;
        }
        public static MachineLifetimeObservation Read()
        {
            if(IntPtr.Size!=8 || Environment.OSVersion.Platform!=PlatformID.Win32NT) throw new IOException("Unsupported Windows restart metadata architecture.");
            var version=new Version {Size=(uint)Marshal.SizeOf(typeof(Version))};
            if(RtlGetVersion(ref version)!=0 || version.Major!=10 || version.Minor!=0 || version.Build!=26300)
                throw new IOException("Unsupported Windows restart metadata layout.");
            var header=Read(0x7ffe0260,20);
            if(BitConverter.ToUInt32(header,0)!=version.Build || BitConverter.ToUInt16(header,10)!=9 ||
                BitConverter.ToUInt32(header,12)!=10 || BitConverter.ToUInt32(header,16)!=0)
                throw new IOException("Windows shared boot metadata layout did not match.");
            string installation;
            using(var baseKey=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))
            using(var key=baseKey.OpenSubKey("SOFTWARE\\Microsoft\\Cryptography",false))
            {
                Guid identifier;
                if(key==null || !Guid.TryParse(key.GetValue("MachineGuid") as string,out identifier) || identifier==Guid.Empty)
                    throw new IOException("Windows installation identity is unavailable.");
                installation=SharedCommandBuffer.Hash("CodexDock.WindowsInstallation."+identifier.ToString("N"));
            }
            var before=BitConverter.ToUInt32(Read(0x7ffe02c4,4),0);
            var uptime=GetTickCount64();
            var after=BitConverter.ToUInt32(Read(0x7ffe02c4,4),0);
            if(before==0 || before!=after) throw new IOException("Windows boot sequence changed during observation.");
            return new MachineLifetimeObservation {Source=Source,Installation=installation,BootSequence=after,UptimeMilliseconds=uptime};
        }
    }
}
