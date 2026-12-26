using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    internal sealed class ProviderMetadataSnapshot
    {
        public int Pid {get;set;}
        public long Birth {get;set;}
        public string Image {get;set;}
        public string WorkingDirectory {get;set;}
        public Dictionary<string,string> Environment {get;set;}
    }

    // Read-only, bounded x64 process-parameter reader. Layout qualification is
    // deliberately limited to the inspected Windows build; no idle/write proof
    // is supplied by a metadata snapshot. Unknown layout/access/state throws.
    internal static class ProviderProcessMetadata
    {
        [StructLayout(LayoutKind.Sequential)] private struct Basic
        {public IntPtr Reserved1,Peb,Reserved2,Reserved3,Pid,Reserved4;}
        [StructLayout(LayoutKind.Sequential)] private struct Region
        {public IntPtr Base,AllocationBase;public uint AllocationProtect;public UIntPtr Size;public uint State,Protect,Type;}
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct Version
        {public uint Size,Major,Minor,Build,Platform;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string ServicePack;}
        [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeProcessHandle OpenProcess(uint rights,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetProcessTimes(SafeProcessHandle process,out long created,out long exited,out long kernel,out long user);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool IsWow64Process2(SafeProcessHandle process,out ushort machine,out ushort nativeMachine);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool ReadProcessMemory(SafeProcessHandle process,IntPtr address,byte[] buffer,UIntPtr size,out UIntPtr read);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern UIntPtr VirtualQueryEx(SafeProcessHandle process,IntPtr address,out Region region,UIntPtr size);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder path,ref int length);
        [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(SafeProcessHandle process,int type,out Basic basic,int size,out int returned);
        [DllImport("ntdll.dll",CharSet=CharSet.Unicode)] private static extern int RtlGetVersion(ref Version version);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr CommandLineToArgvW(string command,out int count);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        private static readonly string[] keys={"CODEX_HOME","CREATIVE_PRODUCTION_HOME","USERPROFILE","NODE_OPTIONS","NODE_PATH"};
        private static readonly Encoding unicode=new UnicodeEncoding(false,false,true);
        private static string ImageHash(string path)
        {try {return RuntimeCompatibility.Hash(path);}catch(Exception) {throw new IOException("Provider executable bytes are unavailable.");}}
        private static void Identity(SafeProcessHandle process,long expectedBirth)
        {
            long born,exited,kernel,user;
            if(!GetProcessTimes(process,out born,out exited,out kernel,out user) || exited!=0 || DateTime.FromFileTimeUtc(born).Ticks!=expectedBirth)
                throw new IOException("The provider process exited or changed identity.");
        }
        private static byte[] Read(SafeProcessHandle process,long address,int count)
        {
            if(address<=0 || count<0 || count>8192) throw new IOException("Invalid bounded process metadata address.");
            var bytes=new byte[count];UIntPtr read;
            if(!ReadProcessMemory(process,new IntPtr(address),bytes,new UIntPtr((uint)count),out read) || read.ToUInt64()!=(ulong)count)
            {Array.Clear(bytes,0,bytes.Length);throw new IOException("Provider metadata memory is unavailable.");}
            return bytes;
        }
        private static string StringAt(SafeProcessHandle process,byte[] header,int offset)
        {
            var count=BitConverter.ToUInt16(header,offset);var maximum=BitConverter.ToUInt16(header,offset+2);
            if(count>8192 || count%2!=0 || maximum<count) throw new IOException("Invalid provider metadata string bounds.");
            if(count==0) return "";
            var bytes=Read(process,BitConverter.ToInt64(header,offset+8),count);
            try {return unicode.GetString(bytes);}finally {Array.Clear(bytes,0,bytes.Length);}
        }
        private static Dictionary<string,string> SelectedEnvironment(SafeProcessHandle process,long address)
        {
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var key=new StringBuilder();var value=new StringBuilder();string selected=null;
            var equals=false;var previousZero=false;var selectedHasData=false;var consumed=0;
            while(consumed<256*1024)
            {
                Region region;
                if(address<=0 || VirtualQueryEx(process,new IntPtr(address),out region,new UIntPtr((uint)Marshal.SizeOf(typeof(Region)))).ToUInt64()!=(ulong)Marshal.SizeOf(typeof(Region)) ||
                    region.State!=0x1000 || (region.Protect&0x101)!=0) throw new IOException("The provider environment region is unavailable.");
                var available=checked(region.Base.ToInt64()+(long)region.Size.ToUInt64()-address);
                var count=(int)Math.Min(Math.Min(4096,256*1024-consumed),available);count-=count%2;
                if(count<=0) throw new IOException("Invalid provider environment region bounds.");
                var bytes=Read(process,address,count);
                try
                {
                    for(var index=0;index<count;index+=2)
                    {
                        var c=(char)(bytes[index]|bytes[index+1]<<8);
                        if(c==0)
                        {
                            if(previousZero) return result;
                            if(selected!=null)
                            {
                                var text=selected=="NODE_OPTIONS" || selected=="NODE_PATH" ? selectedHasData ? "present" : "" : value.ToString();unicode.GetByteCount(text);
                                if(result.ContainsKey(selected)) throw new IOException("Duplicate provider environment roots are unqualified.");
                                result.Add(selected,text);
                            }
                            key.Length=0;value.Length=0;selected=null;selectedHasData=false;equals=false;previousZero=true;continue;
                        }
                        previousZero=false;
                        if(!equals && c=='=')
                        {equals=true;var name=key.ToString();selected=keys.FirstOrDefault(k=>String.Equals(k,name,StringComparison.OrdinalIgnoreCase));continue;}
                        if(!equals) {if(key.Length<128) key.Append(c);else if(key.Length==128) key.Append('!');}
                        else if(selected!=null)
                        {
                            selectedHasData=true;
                            if(selected!="NODE_OPTIONS" && selected!="NODE_PATH")
                            {if(value.Length>=4096) throw new IOException("An allowed provider environment field exceeds its bound.");value.Append(c);}
                        }
                    }
                }
                finally {Array.Clear(bytes,0,bytes.Length);}
                address=checked(address+count);consumed+=count;
            }
            throw new IOException("The provider environment exceeds its bounded observation window.");
        }
        private static void CommandMatches(string command,string imageHash,string script)
        {
            int count;var arguments=CommandLineToArgvW(command,out count);
            if(arguments==IntPtr.Zero) throw new IOException("The provider command metadata could not be decoded.");
            try
            {
                if(count!=2 || Marshal.PtrToStringUni(Marshal.ReadIntPtr(arguments,IntPtr.Size))!=script)
                    throw new IOException("The provider command is not the expected script-only launch.");
                var executable=Marshal.PtrToStringUni(Marshal.ReadIntPtr(arguments));
                if(!Path.IsPathRooted(executable) || ImageHash(executable)!=imageHash)
                    throw new IOException("The provider command's executable identity is unqualified.");
            }
            finally {LocalFree(arguments);}
        }
        private static ProviderMetadataSnapshot Sample(SafeProcessHandle process,int pid,long birth,string image,string imageHash,string script,out byte[] header)
        {
            Basic basic;int returned;
            if(NtQueryInformationProcess(process,0,out basic,Marshal.SizeOf(typeof(Basic)),out returned)!=0 || basic.Pid.ToInt64()!=pid)
                throw new IOException("Provider process parameters are unavailable.");
            var peb=Read(process,basic.Peb.ToInt64()+0x20,8);long parameters;
            try {parameters=BitConverter.ToInt64(peb,0);}finally {Array.Clear(peb,0,peb.Length);}
            header=Read(process,parameters,0x90);
            if(BitConverter.ToUInt32(header,4)<0x90 || (BitConverter.ToUInt32(header,8)&1)==0)
                throw new IOException("The provider parameter layout is unqualified.");
            CommandMatches(StringAt(process,header,0x70),imageHash,script);
            var cwd=StringAt(process,header,0x38);
            if(!HarnessWorkspaceTracker.Absolute(cwd)) throw new IOException("The provider current directory is unqualified.");
            return new ProviderMetadataSnapshot {Pid=pid,Birth=birth,Image=image,WorkingDirectory=cwd,
                Environment=SelectedEnvironment(process,BitConverter.ToInt64(header,0x80))};
        }
        internal static ProviderMetadataSnapshot Read(int pid,long birth,string imageHash,string script)
        {
            var version=new Version {Size=(uint)Marshal.SizeOf(typeof(Version))};
            if(IntPtr.Size!=8 || RtlGetVersion(ref version)!=0 || version.Major!=10 || version.Minor!=0 || version.Build!=26300)
                throw new IOException("Provider metadata layout is not qualified for this Windows build.");
            using(var process=OpenProcess(0x410,false,pid))
            {
                if(process.IsInvalid) throw new IOException("The provider process cannot be observed.");
                Identity(process,birth);ushort machine,nativeMachine;
                if(!IsWow64Process2(process,out machine,out nativeMachine) || machine!=0 || nativeMachine!=0x8664)
                    throw new IOException("Provider metadata requires the qualified native x64 layout.");
                var path=new StringBuilder(32768);var length=path.Capacity;
                if(!QueryFullProcessImageName(process,0,path,ref length) || ImageHash(path.ToString())!=imageHash)
                    throw new IOException("The provider executable does not match the pinned bytes.");
                byte[] first=null,second=null;
                try
                {
                    var a=Sample(process,pid,birth,path.ToString(),imageHash,script,out first);
                    var b=Sample(process,pid,birth,path.ToString(),imageHash,script,out second);Identity(process,birth);
                    if(!first.SequenceEqual(second) || a.WorkingDirectory!=b.WorkingDirectory || a.Environment.Count!=b.Environment.Count ||
                        a.Environment.Any(pair=>!b.Environment.ContainsKey(pair.Key) || b.Environment[pair.Key]!=pair.Value))
                        throw new IOException("Provider settings changed during observation.");
                    return b;
                }
                finally {if(first!=null) Array.Clear(first,0,first.Length);if(second!=null) Array.Clear(second,0,second.Length);}
            }
        }
    }
}
