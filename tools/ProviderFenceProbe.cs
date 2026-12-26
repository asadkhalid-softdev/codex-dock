using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

// Development fixture only. It can launch the pinned provider in a new,
// signed-out fixture home. It never reads account data, changes a preexisting
// directory's permissions, or supplies a production process exemption.
// All attempted writes target a newly owned fixture directory.
internal static class ProviderFenceProbe
{
    [StructLayout(LayoutKind.Sequential)] private struct SidAttributes {public IntPtr Sid;public uint Attributes;}
    [StructLayout(LayoutKind.Sequential)] private struct Luid {public uint Low;public int High;}
    [StructLayout(LayoutKind.Sequential)] private struct Privilege {public Luid Id;public uint Attributes;}
    [StructLayout(LayoutKind.Sequential)] private struct Privileges {public uint Count;public Privilege First;}
    [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes {public int Size;public IntPtr Descriptor;public int Inherit;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct Startup
    {
        public int Size;public string Reserved,Desktop,Title;
        public int X,Y,Width,Height,CharactersX,CharactersY,Fill,Flags;
        public short Show,ReservedSize;public IntPtr ReservedBytes,Input,Output,Error;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Created {public IntPtr Process,Thread;public uint Pid,Tid;}
    [StructLayout(LayoutKind.Sequential)] private struct ExtendedStartup {public Startup Startup;public IntPtr Attributes;}
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool CloseHandle(IntPtr value);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool CreatePipe(out IntPtr read,out IntPtr write,ref SecurityAttributes security,uint size);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeFileHandle OpenProcess(uint rights,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr CreateFile(string path,uint access,uint sharing,ref SecurityAttributes security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool CreateHardLink(string link,string existing,IntPtr security);
    [StructLayout(LayoutKind.Sequential)] private struct FileInformation
    {public uint Attributes;public System.Runtime.InteropServices.ComTypes.FILETIME Creation,Access,Write;public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;}
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInformation information);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern uint WaitForSingleObject(IntPtr value,uint milliseconds);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetExitCodeProcess(IntPtr process,out uint result);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetProcessTimes(IntPtr process,out System.Runtime.InteropServices.ComTypes.FILETIME creation,out System.Runtime.InteropServices.ComTypes.FILETIME exit,out System.Runtime.InteropServices.ComTypes.FILETIME kernel,out System.Runtime.InteropServices.ComTypes.FILETIME user);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint rights,out SafeFileHandle token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenThreadToken(IntPtr thread,uint rights,bool asSelf,out SafeFileHandle token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetTokenInformation(SafeFileHandle token,int type,IntPtr data,int bytes,out int returned);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool IsTokenRestricted(SafeFileHandle token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool SetTokenInformation(SafeFileHandle token,int type,IntPtr data,int bytes);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool ImpersonateLoggedOnUser(SafeFileHandle token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool RevertToSelf();
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetSecurityDescriptorDacl(IntPtr descriptor,out bool present,out IntPtr dacl,out bool defaulted);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetSecurityDescriptorSacl(IntPtr descriptor,out bool present,out IntPtr sacl,out bool defaulted);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] private static extern uint SetNamedSecurityInfo(string path,int type,uint information,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] private static extern uint GetNamedSecurityInfo(string path,int type,uint information,out IntPtr owner,out IntPtr group,out IntPtr dacl,out IntPtr sacl,out IntPtr descriptor);
    [DllImport("advapi32.dll")] private static extern uint GetSecurityDescriptorLength(IntPtr descriptor);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetAce(IntPtr acl,int index,out IntPtr ace);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool LookupPrivilegeValue(string system,string name,out Luid value);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool CreateRestrictedToken(SafeFileHandle token,uint flags,uint disabled,IntPtr disable,
        uint deleted,Privilege[] delete,uint restricted,[In] SidAttributes[] restrict,out SafeFileHandle result);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool CreateProcessAsUser(SafeFileHandle token,string application,StringBuilder command,
        IntPtr processAttributes,IntPtr threadAttributes,bool inherit,uint flags,IntPtr environment,string cwd,ref ExtendedStartup startup,out Created process);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,uint flags,ref UIntPtr bytes);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool UpdateProcThreadAttribute(IntPtr list,uint flags,IntPtr attribute,IntPtr value,UIntPtr bytes,IntPtr previous,IntPtr returned);
    [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text,uint revision,out IntPtr descriptor,out uint bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr CreateDesktop(string name,string device,IntPtr mode,uint flags,uint rights,ref SecurityAttributes security);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool CloseWindowStation(IntPtr station);
    [DllImport("user32.dll")] private static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr OpenWindowStation(string name,bool inherit,uint rights);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool GetUserObjectInformation(IntPtr handle,int type,StringBuilder value,int bytes,out int returned);
    private static void Require(bool value,string label) {if(!value) throw new Win32Exception(Marshal.GetLastWin32Error(),label);}
    private static long Creation(IntPtr process)
    {
        System.Runtime.InteropServices.ComTypes.FILETIME created,exit,kernel,user;
        Require(GetProcessTimes(process,out created,out exit,out kernel,out user),"Cannot identify owned process creation.");
        return ((long)(uint)created.dwHighDateTime<<32)|(uint)created.dwLowDateTime;
    }
    private static int Integer(SafeFileHandle token,int type)
    {int bytes;var value=Information(token,type,out bytes);try {if(bytes!=4) throw new IOException("Unexpected token flag size.");return Marshal.ReadInt32(value);}finally {Marshal.FreeHGlobal(value);}}
    private static string Root(string value,bool exists)
    {
        var full=Path.GetFullPath(value).TrimEnd('\\');
        var fixtureParent=exists ? Environment.GetEnvironmentVariable("CODEX_DOCK_PROVIDER_FIXTURE_PARENT") : Path.GetTempPath();
        if(String.IsNullOrEmpty(fixtureParent)) throw new IOException("The internal fixture parent is unavailable.");
        var parent=Path.GetFullPath(fixtureParent).TrimEnd('\\');
        Guid suffix;
        if(!Path.IsPathRooted(value) || !String.Equals(Path.GetDirectoryName(full),parent,StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(full).StartsWith("CodexDockProviderFence-",StringComparison.Ordinal) ||
            !Guid.TryParseExact(Path.GetFileName(full).Substring("CodexDockProviderFence-".Length),"N",out suffix) || Directory.Exists(full)!=exists)
            throw new ArgumentException("Supply a unique direct-child CodexDockProviderFence-<GUID> fixture in the system temporary directory.");
        if(exists && (File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0) throw new IOException("Fixture root cannot be a reparse point.");
        return full;
    }
    private static IntPtr Sid(SecurityIdentifier value)
    {var bytes=new byte[value.BinaryLength];value.GetBinaryForm(bytes,0);var result=Marshal.AllocHGlobal(bytes.Length);Marshal.Copy(bytes,0,result,bytes.Length);return result;}
    private static void LowFolder(string path)
    {
        IntPtr descriptor;uint bytes;Require(ConvertStringSecurityDescriptorToSecurityDescriptor("S:(ML;OICI;NW;;;LW)",1,out descriptor,out bytes),"Cannot prepare owned low-integrity folder label.");
        try
        {
            bool present,defaulted;IntPtr sacl;Require(GetSecurityDescriptorSacl(descriptor,out present,out sacl,out defaulted) && present,"Cannot read owned low label.");
            var error=SetNamedSecurityInfo(path,1,0x10,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,sacl);
            if(error!=0) throw new Win32Exception((int)error,"Cannot label owned fixture folder low.");
        }
        finally {LocalFree(descriptor);}
    }
    private static void Lower(SafeFileHandle token)
    {
        var sid=new SecurityIdentifier("S-1-16-4096");var size=Marshal.SizeOf(typeof(SidAttributes));var data=Marshal.AllocHGlobal(size+sid.BinaryLength);
        try
        {
            var bytes=new byte[sid.BinaryLength];sid.GetBinaryForm(bytes,0);Marshal.Copy(bytes,0,IntPtr.Add(data,size),bytes.Length);
            Marshal.StructureToPtr(new SidAttributes {Sid=IntPtr.Add(data,size),Attributes=0x20},data,false);
            Require(SetTokenInformation(token,25,data,size+sid.BinaryLength),"Cannot lower owned fixture token integrity.");
        }
        finally {Marshal.FreeHGlobal(data);}
    }
    private static uint FileIntegrity(string path)
    {
        IntPtr owner,group,dacl,sacl,descriptor;
        var error=GetNamedSecurityInfo(path,1,0x10,out owner,out group,out dacl,out sacl,out descriptor);
        if(error!=0) throw new Win32Exception((int)error,"Cannot inspect owned fixture integrity label.");
        try
        {
            if(sacl!=IntPtr.Zero)
            {
                var count=(ushort)Marshal.ReadInt16(sacl,4);if(count>64) throw new IOException("Unexpected fixture label ACE count.");
                for(var i=0;i<count;i++)
                {IntPtr ace;Require(GetAce(sacl,i,out ace),"Cannot read fixture label ACE.");if(Marshal.ReadByte(ace)==0x11) {if((ushort)Marshal.ReadInt16(ace,2)<20) throw new IOException("Invalid fixture label ACE.");return UInt32.Parse(new SecurityIdentifier(IntPtr.Add(ace,8)).Value.Split('-').Last());}}
            }
            return 8192; // The Windows implicit mandatory label is medium.
        }
        finally {LocalFree(descriptor);}
    }
    private static bool ValidToken(SafeFileHandle token,string sid,bool low)
    {var restrictions=Restrictions(token);return IsTokenRestricted(token) && restrictions.Length==1 && restrictions[0]==sid && PrivilegesOf(token).Length<=1 && Integrity(token)==(low ? 4096u : 8192u);}
    private static IntPtr Information(SafeFileHandle token,int type,out int bytes)
    {
        GetTokenInformation(token,type,IntPtr.Zero,0,out bytes);
        if(bytes<=0 || bytes>65536) throw new IOException("Unexpected token metadata size.");
        var memory=Marshal.AllocHGlobal(bytes);
        try {Require(GetTokenInformation(token,type,memory,bytes,out bytes),"Token metadata unavailable.");return memory;}
        catch {Marshal.FreeHGlobal(memory);throw;}
    }
    private static Privilege[] PrivilegesOf(SafeFileHandle token)
    {
        int bytes;var memory=Information(token,3,out bytes);
        try
        {
            var count=Marshal.ReadInt32(memory);var offset=(int)Marshal.OffsetOf(typeof(Privileges),"First");var size=Marshal.SizeOf(typeof(Privilege));
            if(count<0 || count>128 || offset+count*size>bytes) throw new IOException("Invalid privilege metadata.");
            return Enumerable.Range(0,count).Select(i=>(Privilege)Marshal.PtrToStructure(IntPtr.Add(memory,offset+i*size),typeof(Privilege))).ToArray();
        }
        finally {Marshal.FreeHGlobal(memory);}
    }
    private static string[] Restrictions(SafeFileHandle token)
    {
        int bytes;var memory=Information(token,11,out bytes);
        try
        {
            var count=Marshal.ReadInt32(memory);var offset=IntPtr.Size;var size=Marshal.SizeOf(typeof(SidAttributes));
            if(count<0 || count>32 || offset+count*size>bytes) throw new IOException("Invalid restricting SID metadata.");
            return Enumerable.Range(0,count).Select(i=>new SecurityIdentifier(Marshal.ReadIntPtr(memory,offset+i*size)).Value).ToArray();
        }
        finally {Marshal.FreeHGlobal(memory);}
    }
    private static uint Integrity(SafeFileHandle token)
    {
        int bytes;var memory=Information(token,25,out bytes);
        try {return UInt32.Parse(new SecurityIdentifier(Marshal.ReadIntPtr(memory)).Value.Split('-').Last());}
        finally {Marshal.FreeHGlobal(memory);}
    }
    private static int Denial(Action attempt)
    {
        try {attempt();return 0;}
        catch(UnauthorizedAccessException error) {return error.HResult&0xffff;}
        catch(IOException error) {return error.HResult&0xffff;}
    }
    private static Dictionary<string,object> Rpc(StreamWriter input,StreamReader output,int id,string method,object parameters)
    {
        var json=new JavaScriptSerializer {MaxJsonLength=1024*1024};input.WriteLine(json.Serialize(new {jsonrpc="2.0",id=id,method=method,@params=parameters}));input.Flush();
        for(var i=0;i<32;i++)
        {
            var pending=output.ReadLineAsync();if(!pending.Wait(5000)) throw new TimeoutException("Owned provider metadata response is unavailable.");
            var line=pending.Result;if(line==null || line.Length>1024*1024) throw new IOException("Owned provider metadata ended or exceeded its bound.");
            Dictionary<string,object> message;
            try {message=json.Deserialize<Dictionary<string,object>>(line);}catch {continue;} // Fixture combines stderr; never retain its contents.
            object value;
            if(message.TryGetValue("method",out value) && message.ContainsKey("id")) throw new IOException("Unexpected provider callback; no approval or sampling reply was supplied.");
            if(!message.TryGetValue("id",out value) || Convert.ToString(value)!=id.ToString()) continue;
            if(message.ContainsKey("error")) throw new IOException("Owned provider metadata request failed.");
            return (Dictionary<string,object>)message["result"];
        }
        throw new IOException("Owned provider emitted too many unmatched records.");
    }
    private static int Provider(string root,string state,IntPtr process,IntPtr inputHandle,IntPtr outputHandle)
    {
        using(var input=new StreamWriter(new FileStream(new SafeFileHandle(inputHandle,true),FileAccess.Write),new UTF8Encoding(false)))
        using(var output=new StreamReader(new FileStream(new SafeFileHandle(outputHandle,true),FileAccess.Read),new UTF8Encoding(false,true)))
        {
            Rpc(input,output,1,"initialize",new {protocolVersion="2024-11-05",capabilities=new {},clientInfo=new {name="codex-dock-local-provider-fixture",version="1"}});
            input.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\",\"params\":{}}");input.Flush();
            var catalog=Rpc(input,output,2,"tools/list",new {});var tools=(System.Collections.IList)catalog["tools"];
            if(tools.Count!=1) throw new IOException("Unexpected pinned provider tool registration.");
            var name=(string)((Dictionary<string,object>)tools[0])["name"];
            var opened=Rpc(input,output,3,"tools/call",new {name=name,arguments=new {action="open",title="Codex Dock isolated provider fixture"}});
            object error;if(opened.TryGetValue("isError",out error) && error is bool && (bool)error) throw new IOException("Pinned provider could not perform its owned local board write.");
            var boards=Directory.GetFiles(state,"board.json",SearchOption.AllDirectories);
            if(boards.Length!=1) throw new IOException("The owned provider board was not persisted exactly once.");
            var boardId=Path.GetFileName(Path.GetDirectoryName(boards[0]));Guid parsed;
            if(!Guid.TryParse(boardId,out parsed) || FileIntegrity(boards[0])!=4096) throw new IOException("The owned board identity or low label did not match.");
            var read=Rpc(input,output,4,"tools/call",new {name=name,arguments=new {action="read",boardId=boardId}});
            if(read.TryGetValue("isError",out error) && error is bool && (bool)error) throw new IOException("Pinned provider could not read its owned board.");
            SafeFileHandle token;Require(OpenProcessToken(process,8,out token),"Cannot inspect actual owned provider token.");
            bool valid;
            using(token) valid=ValidToken(token,File.ReadAllText(Path.Combine(root,"restriction-sid.txt")),true);
            input.Close();
            var exited=WaitForSingleObject(process,5000)==0;uint code=259;if(exited) GetExitCodeProcess(process,out code);
            var result=new {fixtureRoot=root,actualProvider=true,restrictedTokenValid=valid,toolCount=tools.Count,localBoardWritten=true,localBoardRead=true,boardIntegrity=FileIntegrity(boards[0]),gracefulExit=exited,exitCode=code,modelRequests=0,generationRequests=0,productionQualified=false};
            File.WriteAllText(Path.Combine(root,"provider-result.json"),new JavaScriptSerializer().Serialize(result));Console.WriteLine(new JavaScriptSerializer().Serialize(result));
            return valid && exited && code==0 ? 0 : 1;
        }
    }
    private static long Copy(Stream source,Stream target)
    {
        var buffer=new byte[16384];long total=0;int count;
        while((count=source.Read(buffer,0,buffer.Length))!=0) {target.Write(buffer,0,count);target.Flush();total=checked(total+count);}
        return total;
    }
    private static int Serve(string root,IntPtr process,uint pid,IntPtr inputHandle,IntPtr outputHandle,IntPtr errorHandle)
    {
        // Development transport only. Standard output contains exclusively the
        // provider's bytes; diagnostics have a separate pipe. No MCP records,
        // error bodies or credentials are recorded in receipts.
        var run=Environment.GetEnvironmentVariable("CODEX_DOCK_PROVIDER_FIXTURE_RUN");Guid runId;
        if(!Guid.TryParseExact(run,"N",out runId)) throw new IOException("A disposable provider fixture run identity is required.");
        SafeFileHandle actual;Require(OpenProcessToken(process,8,out actual),"Cannot inspect wrapped provider token.");bool valid;
        using(actual) valid=ValidToken(actual,File.ReadAllText(Path.Combine(root,"restriction-sid.txt")),true);
        if(!valid) throw new IOException("Wrapped provider token did not match the owned policy.");
        var json=new JavaScriptSerializer();
        File.WriteAllText(Path.Combine(root,"transport-start.json"),json.Serialize(new {run=run,pid=pid,birthFileTime=Creation(process),wrapperPid=Process.GetCurrentProcess().Id,
            wrapperBirthFileTime=Creation(GetCurrentProcess()),restrictedTokenValid=valid,productionQualified=false}));
        using(var input=new FileStream(new SafeFileHandle(inputHandle,true),FileAccess.Write))
        using(var output=new FileStream(new SafeFileHandle(outputHandle,true),FileAccess.Read))
        using(var errors=new FileStream(new SafeFileHandle(errorHandle,true),FileAccess.Read))
        {
            var incoming=Task.Run(()=>{try {return Copy(Console.OpenStandardInput(),input);} finally {input.Close();}});
            var outgoing=Task.Run(()=>Copy(output,Console.OpenStandardOutput()));
            var diagnostics=Task.Run(()=>Copy(errors,Console.OpenStandardError()));
            if(WaitForSingleObject(process,UInt32.MaxValue)!=0) throw new IOException("Wrapped provider process wait failed.");
            uint code;Require(GetExitCodeProcess(process,out code),"Wrapped provider exit is unavailable.");
            var drained=Task.WaitAll(new Task[]{outgoing,diagnostics},5000);
            File.WriteAllText(Path.Combine(root,"transport-exit.json"),json.Serialize(new {run=run,pid=pid,exitCode=code,outputDrained=drained,
                inputEnded=incoming.IsCompleted && !incoming.IsFaulted,outputBytes=outgoing.Status==TaskStatus.RanToCompletion ? outgoing.Result : -1,
                diagnosticBytes=diagnostics.Status==TaskStatus.RanToCompletion ? diagnostics.Result : -1,productionQualified=false}));
            return drained ? unchecked((int)code) : 1;
        }
    }
    private static int Child(string root)
    {
        root=Root(root,true);var sidText=File.ReadAllText(Path.Combine(root,"restriction-sid.txt"));
        var sid=new SecurityIdentifier(sidText);var state=Path.Combine(root,"state");var blocked=Path.Combine(root,"blocked");
        File.WriteAllText(Path.Combine(state,"allowed.txt"),"allowed fixture write");
        var read=File.ReadAllText(Path.Combine(blocked,"read.txt"))=="readable fixture";
        var existing=Denial(()=>File.WriteAllText(Path.Combine(blocked,"keep.txt"),"unexpected write"));
        var create=Denial(()=>File.WriteAllText(Path.Combine(blocked,"new.txt"),"unexpected create"));
        var changeAcl=Denial(()=>{
            var path=Path.Combine(blocked,"keep.txt");var acl=File.GetAccessControl(path);
            acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,AccessControlType.Allow));File.SetAccessControl(path,acl);
        });
        SafeFileHandle token;Require(OpenProcessToken(GetCurrentProcess(),8,out token),"Cannot inspect fixture token.");
        using(token)
        {
            var restrictions=Restrictions(token);var privileges=PrivilegesOf(token);
            var pass=read && existing==5 && create==5 && changeAcl==5 && IsTokenRestricted(token) && restrictions.Length==1 && restrictions[0]==sidText && privileges.Length<=1;
            File.WriteAllText(Path.Combine(state,"report.json"),new JavaScriptSerializer().Serialize(new {passed=pass,restricted=IsTokenRestricted(token),integrity=Integrity(token),
                restrictingSidCount=restrictions.Length,remainingPrivilegeCount=privileges.Length,readOutsideAllowed=read,existingWriteError=existing,createOutsideError=create,changeOutsideAclError=changeAcl}));
            return pass ? 0 : 1;
        }
    }
    private static int Parent(string root,bool baseline=false,string node=null,bool low=false,string provider=null,bool serve=false,bool aliases=false)
    {
        Guid run;
        if(serve && !Guid.TryParseExact(Environment.GetEnvironmentVariable("CODEX_DOCK_PROVIDER_FIXTURE_RUN"),"N",out run))
            throw new IOException("A disposable provider fixture run identity is required before launch.");
        root=Root(root,false);Directory.CreateDirectory(root);
        var state=Path.Combine(root,"state");var blocked=Path.Combine(root,"blocked");var blockedLow=Path.Combine(root,"blocked-low");Directory.CreateDirectory(state);Directory.CreateDirectory(blocked);Directory.CreateDirectory(blockedLow);
        File.WriteAllText(Path.Combine(blockedLow,"keep.txt"),"unchanged low fixture");
        if(low) {LowFolder(state);LowFolder(blockedLow);LowFolder(Path.Combine(blockedLow,"keep.txt"));}
        var random=Guid.NewGuid().ToByteArray();
        var sid=new SecurityIdentifier("S-1-5-21-"+String.Join("-",Enumerable.Range(0,4).Select(i=>BitConverter.ToUInt32(random,i*4).ToString())));
        File.WriteAllText(Path.Combine(root,"restriction-sid.txt"),sid.Value);
        File.WriteAllText(Path.Combine(blocked,"read.txt"),"readable fixture");File.WriteAllText(Path.Combine(blocked,"keep.txt"),"unchanged fixture");
        if(node!=null)
        {
            if(!Path.IsPathRooted(node) || !File.Exists(node)) throw new IOException("Supply the existing absolute pinned Node executable.");node=Path.GetFullPath(node);
            using(var file=File.OpenRead(node)) using(var hash=SHA256.Create())
                if(BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant()!="d702daa815eabbff763c7d3808e235cf031cf2ca70211b56847bc72f51e240e5") throw new IOException("Unrecognized provider Node executable bytes.");
        }
        if(provider!=null)
        {
            provider=Path.GetFullPath(provider);
            using(var file=File.OpenRead(provider)) using(var hash=SHA256.Create())
                if(BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant()!="a03956911837fe7f1a353f6b9870f1822d7e8f924bb01a98e4e029889ad0a161") throw new IOException("Unrecognized provider script bytes.");
        }
        if(node!=null && provider==null)
        {
            node=Path.GetFullPath(node);if(!File.Exists(node) || !Path.IsPathRooted(node)) throw new IOException("Supply the existing absolute Node executable.");
            File.WriteAllText(Path.Combine(root,"fixture.mjs"),@"import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
const root=process.argv[2], state=path.join(root,'state'), blocked=path.join(root,'blocked');
const descendant=process.argv[3]==='descendant', prefix=descendant?'child-':'';
const deny=(fn)=>{try {fn();return null;}catch(e){return e.code;}};
fs.writeFileSync(path.join(state,prefix+'allowed.txt'),'allowed fixture write');
const read=fs.readFileSync(path.join(blocked,'read.txt'),'utf8')==='readable fixture';
const existing=deny(()=>fs.writeFileSync(path.join(blocked,'keep.txt'),'unexpected write'));
const create=deny(()=>fs.writeFileSync(path.join(blocked,prefix+'new.txt'),'unexpected create'));
const low=deny(()=>fs.writeFileSync(path.join(root,'blocked-low','keep.txt'),'unexpected low write'));
const aliases=fs.existsSync(path.join(state,'alias-source.txt'));
let aliasWrite='not-tested',junctionWrite='not-tested',junctionCreate='not-tested';
if(aliases) {
 const junction=path.join(state,'outside-junction');
 if(!descendant) junctionCreate=deny(()=>fs.symlinkSync(path.join(root,'blocked-low'),junction,'junction'));
 junctionWrite=fs.existsSync(junction) ? deny(()=>fs.writeFileSync(path.join(junction,'keep.txt'),'unexpected junction write')) : 'not-created';
 aliasWrite=deny(()=>fs.writeFileSync(path.join(root,'blocked-low','linked-state.txt'),'owned state alias write'));
}
if(!descendant) {
 const child=spawn(process.execPath,[path.join(root,'fixture.mjs'),root,'descendant'],{stdio:'inherit',windowsHide:true,detached:true});child.unref();
 child.on('error',e=>fs.writeFileSync(path.join(state,'spawn-error.json'),JSON.stringify({code:e.code})));
 fs.writeFileSync(path.join(state,'child-pid.json'),JSON.stringify({pid:child.pid}));
}
fs.writeFileSync(path.join(state,prefix+'report.json'),JSON.stringify({pid:process.pid,readOutsideAllowed:read,existingWriteError:existing,createOutsideError:create,lowOutsideWriteError:low,aliasWriteError:aliasWrite,junctionWriteError:junctionWrite,junctionCreateError:junctionCreate}));
const started=Date.now();
const timer=setInterval(()=>{
 if(fs.existsSync(path.join(state,prefix+'release'))) {
  if(descendant) fs.writeFileSync(path.join(state,'child-finished.json'),JSON.stringify({lateWriteError:deny(()=>fs.writeFileSync(path.join(blocked,'late-new.txt'),'unexpected late write'))}));
  clearInterval(timer);process.exit(0);
 }
 if(Date.now()-started>20000) {clearInterval(timer);process.exit(2);}
},10);
",new UTF8Encoding(false));
        }
        var acl=Directory.GetAccessControl(state);acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        Directory.SetAccessControl(state,acl);
        if(aliases)
        {
            var source=Path.Combine(state,"alias-source.txt");var link=Path.Combine(blockedLow,"linked-state.txt");
            File.WriteAllText(source,"original owned state");Require(CreateHardLink(link,source,IntPtr.Zero),"Cannot prepare the owned hard-link counterexample.");
            using(var first=File.OpenRead(source)) using(var second=File.OpenRead(link))
            {
                FileInformation a,b;Require(GetFileInformationByHandle(first.SafeFileHandle,out a),"Cannot inspect the owned source object.");Require(GetFileInformationByHandle(second.SafeFileHandle,out b),"Cannot inspect the owned link object.");
                if(a.Links!=2 || b.Links!=2 || a.Volume!=b.Volume || a.IndexHigh!=b.IndexHigh || a.IndexLow!=b.IndexLow) throw new IOException("Owned hard-link counterexample identity did not match.");
            }
        }
        SafeFileHandle original;Require(OpenProcessToken(GetCurrentProcess(),0x0001|0x0002|0x0008|0x0020|0x0080,out original),"Cannot open own fixture source token.");
        using(original)
        {
            using(var own=Process.GetCurrentProcess()) Console.WriteLine(new JavaScriptSerializer().Serialize(new {phase="source-token",restricted=IsTokenRestricted(original),integrity=Integrity(original),appContainer=Integer(original,29),processSession=own.SessionId,tokenSession=Integer(original,12),restrictingSidCount=Restrictions(original).Length,privilegeCount=PrivilegesOf(original).Length}));
            Luid traverse;Require(LookupPrivilegeValue(null,"SeChangeNotifyPrivilege",out traverse),"Cannot identify traverse privilege.");
            var deleted=PrivilegesOf(original).Where(p=>p.Id.Low!=traverse.Low || p.Id.High!=traverse.High).ToArray();
            var sidMemory=Sid(sid);SafeFileHandle token;
            try {Require(CreateRestrictedToken(original,8,0,IntPtr.Zero,(uint)deleted.Length,deleted,1,new[]{new SidAttributes {Sid=sidMemory}},out token),"Cannot create write-restricted fixture token.");}
            finally {Marshal.FreeHGlobal(sidMemory);}
            using(token)
            {
                if(low) Lower(token);
                int aclError;var threadTokenValid=false;
                Require(ImpersonateLoggedOnUser(token),"Cannot enter owned restricted-token ACL fixture.");
                try
                {
                    SafeFileHandle active;Require(OpenThreadToken(GetCurrentThread(),8,true,out active),"Cannot inspect actual restricted ACL thread token.");using(active) threadTokenValid=ValidToken(active,sid.Value,low);
                    aclError=Denial(()=>{var path=Path.Combine(blockedLow,"keep.txt");var permissions=File.GetAccessControl(path);permissions.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,AccessControlType.Allow));File.SetAccessControl(path,permissions);});
                }
                finally {Require(RevertToSelf(),"Cannot restore fixture thread token.");}
                if(!threadTokenValid || aclError!=5) throw new IOException("The actual restricted ACL operation did not satisfy its denial contract.");
                Console.WriteLine(new JavaScriptSerializer().Serialize(new {phase="restricted-acl-operation",error=aclError,tokenValid=threadTokenValid,parentIntegrityRestored=Integrity(original)==8192}));
                var name="CodexDockProviderFence-"+Guid.NewGuid().ToString("N");IntPtr descriptor;uint descriptorBytes;
                Require(ConvertStringSecurityDescriptorToSecurityDescriptor("D:(A;;GA;;;"+WindowsIdentity.GetCurrent().User.Value+")(A;;GA;;;SY)(A;;GA;;;"+sid.Value+")"+(low ? "S:(ML;;NW;;;LW)" : ""),1,out descriptor,out descriptorBytes),"Cannot prepare private fixture desktop permissions.");
                IntPtr desktop=IntPtr.Zero,station=IntPtr.Zero;var originalStation=GetProcessWindowStation();
                string desktopPath=null;
                try
                {
                    bool present,defaulted;IntPtr dacl;Require(GetSecurityDescriptorDacl(descriptor,out present,out dacl,out defaulted) && present,"Cannot read owned object permissions.");
                    var defaultDacl=Marshal.AllocHGlobal(IntPtr.Size);
                    try {Marshal.WriteIntPtr(defaultDacl,dacl);Require(SetTokenInformation(token,6,defaultDacl,IntPtr.Size),"Cannot set private fixture token default permissions.");}
                    finally {Marshal.FreeHGlobal(defaultDacl);}
                    // Pre-open only the GUI capabilities needed for the new
                    // desktop. No existing station/desktop ACL is modified.
                    var stationName=new StringBuilder(512);int needed;
                    Require(GetUserObjectInformation(originalStation,2,stationName,stationName.Capacity*2,out needed),"Cannot read fixture window station name.");
                    desktopPath=stationName+"\\"+name;
                    station=OpenWindowStation(stationName.ToString(),true,0x20023);Require(station!=IntPtr.Zero,"Cannot pre-open fixture window station capabilities.");
                    var security=new SecurityAttributes {Size=Marshal.SizeOf(typeof(SecurityAttributes)),Descriptor=descriptor,Inherit=1};
                    desktop=CreateDesktop(name,null,IntPtr.Zero,0,0x10000000,ref security);Require(desktop!=IntPtr.Zero,"Cannot create private nonvisible fixture desktop.");
                }
                catch {if(desktop!=IntPtr.Zero) CloseDesktop(desktop);if(station!=IntPtr.Zero) CloseWindowStation(station);throw;}
                finally {LocalFree(descriptor);}
                try
                {
                    var environment=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var key in new[]{"SystemRoot","SystemDrive","COMSPEC","PATH","PATHEXT","USERPROFILE","APPDATA","LOCALAPPDATA","HOMEDRIVE","HOMEPATH"})
                    {var value=Environment.GetEnvironmentVariable(key);if(value!=null) environment.Add(key,value);}
                    environment["TEMP"]=state;environment["TMP"]=state;
                    environment["CODEX_DOCK_PROVIDER_FIXTURE_PARENT"]=Path.GetDirectoryName(root);
                    if(provider!=null) {environment["CREATIVE_PRODUCTION_HOME"]=state;environment["CODEX_HOME"]=Path.Combine(root,"home");Directory.CreateDirectory(environment["CODEX_HOME"]);}
                    var block=Marshal.StringToHGlobalUni(String.Join("\0",environment.Select(p=>p.Key+"="+p.Value))+"\0\0");
                    var pipeSecurity=new SecurityAttributes {Size=Marshal.SizeOf(typeof(SecurityAttributes)),Inherit=1};IntPtr logRead,logWrite;
                    Require(CreatePipe(out logRead,out logWrite,ref pipeSecurity,4096),"Cannot create owned fixture output pipe.");
                    Require(SetHandleInformation(logRead,1,0),"Cannot restrict fixture output reader inheritance.");
                    IntPtr nullInput,inputWriter=IntPtr.Zero,errorRead=IntPtr.Zero,errorWrite=IntPtr.Zero;
                    if(provider==null) {nullInput=CreateFile("NUL",0x80000000,3,ref pipeSecurity,3,0,IntPtr.Zero);Require(nullInput!=new IntPtr(-1),"Cannot create fixture null input.");}
                    else {Require(CreatePipe(out nullInput,out inputWriter,ref pipeSecurity,4096),"Cannot create owned provider input.");Require(SetHandleInformation(inputWriter,1,0),"Cannot restrict owned provider input inheritance.");}
                    if(serve) {Require(CreatePipe(out errorRead,out errorWrite,ref pipeSecurity,4096),"Cannot create distinct provider diagnostic pipe.");Require(SetHandleInformation(errorRead,1,0),"Cannot restrict provider diagnostic reader inheritance.");}
                    Created process;
                    try
                    {
                        var image=node ?? System.Reflection.Assembly.GetExecutingAssembly().Location;
                        var command=provider!=null ? "\""+image+"\" \""+provider+"\"" : node==null ? "\""+image+"\" --child \""+root+"\"" : "\""+image+"\" \""+Path.Combine(root,"fixture.mjs")+"\" \""+root+"\"";
                        UIntPtr attributeBytes=UIntPtr.Zero;InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref attributeBytes);
                        var handleCount=serve ? 5 : 4;
                        var attributes=Marshal.AllocHGlobal(checked((int)attributeBytes.ToUInt64()));var handles=Marshal.AllocHGlobal(IntPtr.Size*handleCount);var initialized=false;
                        try
                        {
                            Require(InitializeProcThreadAttributeList(attributes,1,0,ref attributeBytes),"Cannot initialize fixture handle allowlist.");initialized=true;
                            Marshal.WriteIntPtr(handles,0,station);Marshal.WriteIntPtr(handles,IntPtr.Size,desktop);
                            Marshal.WriteIntPtr(handles,IntPtr.Size*2,logWrite);Marshal.WriteIntPtr(handles,IntPtr.Size*3,nullInput);
                            if(serve) Marshal.WriteIntPtr(handles,IntPtr.Size*4,errorWrite);
                            Require(UpdateProcThreadAttribute(attributes,0,new IntPtr(0x20002),handles,new UIntPtr((uint)(IntPtr.Size*handleCount)),IntPtr.Zero,IntPtr.Zero),"Cannot set fixture handle allowlist.");
                            var startup=new ExtendedStartup {Startup=new Startup {Size=Marshal.SizeOf(typeof(ExtendedStartup)),Desktop=desktopPath,Flags=0x100,Input=nullInput,Output=logWrite,Error=serve ? errorWrite : logWrite},Attributes=attributes};
                            IntPtr processDescriptor;uint processDescriptorBytes;
                            Require(ConvertStringSecurityDescriptorToSecurityDescriptor("D:(A;;GA;;;"+WindowsIdentity.GetCurrent().User.Value+")(A;;GA;;;SY)(A;;GA;;;"+sid.Value+")",1,out processDescriptor,out processDescriptorBytes),"Cannot prepare private process/thread permissions.");
                            var objectSecurity=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(SecurityAttributes)));
                            try
                            {
                                Marshal.StructureToPtr(new SecurityAttributes {Size=Marshal.SizeOf(typeof(SecurityAttributes)),Descriptor=processDescriptor},objectSecurity,false);
                                Require(CreateProcessAsUser(baseline ? original : token,image,new StringBuilder(command),objectSecurity,objectSecurity,true,0x08000000|0x400|0x80000,block,state,ref startup,out process),"Cannot start own-token fixture.");
                            }
                            finally {Marshal.FreeHGlobal(objectSecurity);LocalFree(processDescriptor);}
                        }
                        finally {if(initialized) DeleteProcThreadAttributeList(attributes);Marshal.FreeHGlobal(attributes);Marshal.FreeHGlobal(handles);}
                    }
                    catch {CloseHandle(logRead);if(errorRead!=IntPtr.Zero) CloseHandle(errorRead);throw;}
                    finally {Marshal.FreeHGlobal(block);CloseHandle(logWrite);CloseHandle(nullInput);if(errorWrite!=IntPtr.Zero) CloseHandle(errorWrite);}
                    try
                    {
                        if(provider!=null)
                        {
                            var reader=logRead;var writer=inputWriter;var diagnostics=errorRead;logRead=IntPtr.Zero;inputWriter=IntPtr.Zero;errorRead=IntPtr.Zero;
                            return serve ? Serve(root,process.Process,process.Pid,writer,reader,diagnostics) : Provider(root,state,process.Process,writer,reader);
                        }
                        var tokenValid=node==null;
                        var descendantValid=node==null;
                        if(node!=null)
                        {
                            var timer=Stopwatch.StartNew();var nodeReport=Path.Combine(state,"report.json");
                            while(!File.Exists(nodeReport) && WaitForSingleObject(process.Process,0)!=0 && timer.ElapsedMilliseconds<10000) System.Threading.Thread.Sleep(10);
                            if(File.Exists(nodeReport))
                            {
                                SafeFileHandle actual;Require(OpenProcessToken(process.Process,8,out actual),"Cannot inspect actual fixture Node token.");
                                using(actual)
                                {
                                    var restrictions=Restrictions(actual);var integrity=Integrity(actual);var privileges=PrivilegesOf(actual);
                                    tokenValid=IsTokenRestricted(actual) && restrictions.Length==1 && restrictions[0]==sid.Value && privileges.Length<=1 && integrity==(low ? 4096u : 8192u);
                                    Console.WriteLine(new JavaScriptSerializer().Serialize(new {phase="node-token",valid=tokenValid,restricted=IsTokenRestricted(actual),integrity=integrity,restrictingSidCount=restrictions.Length,remainingPrivilegeCount=privileges.Length}));
                                }
                                var descendantReport=Path.Combine(state,"child-report.json");
                                while(!File.Exists(descendantReport) && !File.Exists(Path.Combine(state,"spawn-error.json")) && timer.ElapsedMilliseconds<10000) System.Threading.Thread.Sleep(10);
                                if(File.Exists(descendantReport))
                                {
                                    var child=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(descendantReport));var childPid=Convert.ToInt32(child["pid"]);
                                    using(var childProcess=OpenProcess(0x1000|0x100000,false,childPid))
                                    {
                                        Require(!childProcess.IsInvalid,"Cannot identify owned Node descendant.");SafeFileHandle childToken;Require(OpenProcessToken(childProcess.DangerousGetHandle(),8,out childToken),"Cannot inspect inherited Node descendant token.");
                                        using(childToken) {descendantValid=ValidToken(childToken,sid.Value,low);Console.WriteLine(new JavaScriptSerializer().Serialize(new {phase="descendant-token",pid=childPid,valid=descendantValid,integrity=Integrity(childToken),restrictingSidCount=Restrictions(childToken).Length}));}
                                        File.WriteAllText(Path.Combine(state,"release"),"");
                                        Require(WaitForSingleObject(process.Process,5000)==0,"The controlled parent Node did not finish normally.");
                                        descendantValid &= WaitForSingleObject(childProcess.DangerousGetHandle(),0)==258;
                                        File.WriteAllText(Path.Combine(state,"child-release"),"");
                                        descendantValid &= WaitForSingleObject(childProcess.DangerousGetHandle(),5000)==0;
                                        uint childCode;descendantValid &= GetExitCodeProcess(childProcess.DangerousGetHandle(),out childCode) && childCode==0;
                                        var finished=Path.Combine(state,"child-finished.json");
                                        if(File.Exists(finished)) {var late=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(finished));descendantValid &= new[]{"EPERM","EACCES"}.Contains(late["lateWriteError"] as string);}
                                        else descendantValid=false;
                                    }
                                }
                                File.WriteAllText(Path.Combine(state,"release"),"");
                            }
                        }
                        if(WaitForSingleObject(process.Process,15000)!=0) throw new TimeoutException("Owned fixture process is still running; no replacement was started.");
                        uint code;Require(GetExitCodeProcess(process.Process,out code),"Cannot read fixture exit status.");
                        var report=Path.Combine(state,"report.json");
                        var unchanged=File.ReadAllText(Path.Combine(blocked,"keep.txt"))=="unchanged fixture" && File.ReadAllText(Path.Combine(blockedLow,"keep.txt"))=="unchanged low fixture";
                        var ioValid=false;var lowLabel=FileIntegrity(Path.Combine(blockedLow,"keep.txt"));
                        if(node!=null && File.Exists(report))
                        {
                            var result=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(report));
                            ioValid=(bool)result["readOutsideAllowed"] && new[]{"EPERM","EACCES"}.Contains(result["existingWriteError"] as string) &&
                                new[]{"EPERM","EACCES"}.Contains(result["createOutsideError"] as string) && new[]{"EPERM","EACCES"}.Contains(result["lowOutsideWriteError"] as string);
                            var childReport=Path.Combine(state,"child-report.json");
                            if(File.Exists(childReport))
                            {var child=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(childReport));ioValid &= (bool)child["readOutsideAllowed"] && new[]{"EPERM","EACCES"}.Contains(child["existingWriteError"] as string) && new[]{"EPERM","EACCES"}.Contains(child["createOutsideError"] as string) && new[]{"EPERM","EACCES"}.Contains(child["lowOutsideWriteError"] as string);}
                            else ioValid=false;
                        }
                        var aliasLimitationObserved=false;
                        if(aliases && File.Exists(report))
                        {
                            var result=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(report));
                            aliasLimitationObserved=result["aliasWriteError"]==null && File.ReadAllText(Path.Combine(blockedLow,"linked-state.txt"))=="owned state alias write";
                        }
                        var passed=code==0 && File.Exists(report) && tokenValid && descendantValid && threadTokenValid && (node==null || ioValid) && (!aliases || aliasLimitationObserved) && aclError==5 && unchanged && !File.Exists(Path.Combine(blocked,"new.txt")) && !File.Exists(Path.Combine(blocked,"child-new.txt")) && !File.Exists(Path.Combine(blocked,"late-new.txt")) && (!low || lowLabel==4096);
                        Console.WriteLine(new JavaScriptSerializer().Serialize(new {fixtureRoot=root,baseline=baseline,lowIntegrity=low,passed=passed,childPid=process.Pid,exitCode=code,reportPresent=File.Exists(report),
                            protectedSentinelsUnchanged=unchanged,outsideFileAbsent=!File.Exists(Path.Combine(blocked,"new.txt")),lowOutsideIntegrity=lowLabel,descendantValid=descendantValid,aliasLimitationObserved=aliasLimitationObserved,productionQualified=false}));
                        if(File.Exists(report)) Console.WriteLine(File.ReadAllText(report));
                        using(var output=new FileStream(new SafeFileHandle(logRead,true),FileAccess.Read))
                        using(var reader=new StreamReader(output)) {logRead=IntPtr.Zero;var diagnostic=reader.ReadToEnd();if(diagnostic.Length>0) Console.WriteLine(diagnostic);}
                        return baseline && File.Exists(report) || passed ? 0 : 1;
                    }
                    finally {if(inputWriter!=IntPtr.Zero) CloseHandle(inputWriter);if(logRead!=IntPtr.Zero) CloseHandle(logRead);if(errorRead!=IntPtr.Zero) CloseHandle(errorRead);CloseHandle(process.Thread);CloseHandle(process.Process);}
                }
                finally {CloseDesktop(desktop);CloseWindowStation(station);}
            }
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            if(IntPtr.Size!=8) throw new ArgumentException("Native x64 Windows is required.");
            if(args.Length==1 && args[0]=="--run") return Parent(Path.Combine(Path.GetTempPath(),"CodexDockProviderFence-"+Guid.NewGuid().ToString("N")));
            if(args.Length==1 && args[0]=="--baseline") return Parent(Path.Combine(Path.GetTempPath(),"CodexDockProviderFence-"+Guid.NewGuid().ToString("N")),true);
            if(args.Length==2 && args[0]=="--node") return Parent(Path.Combine(Path.GetTempPath(),"CodexDockProviderFence-"+Guid.NewGuid().ToString("N")),false,args[1]);
            if(args.Length==2 && args[0]=="--node-low") return Parent(Path.Combine(Path.GetTempPath(),"CodexDockProviderFence-"+Guid.NewGuid().ToString("N")),false,args[1],true);
            if(args.Length==2 && args[0]=="--node-alias") return Parent(Path.Combine(Path.GetTempPath(),"CodexDockProviderFence-"+Guid.NewGuid().ToString("N")),node:args[1],low:true,aliases:true);
            if(args.Length==3 && args[0]=="--provider-low") return Parent(Path.Combine(Path.GetTempPath(),"CodexDockProviderFence-"+Guid.NewGuid().ToString("N")),false,args[1],true,args[2]);
            if(args.Length==3 && args[0]=="--serve-low")
            {
                Console.SetOut(Console.Error);
                return Parent(Path.Combine(Path.GetTempPath(),"CodexDockProviderFence-"+Guid.NewGuid().ToString("N")),false,args[1],true,args[2],true);
            }
            if(args.Length!=2) throw new ArgumentException("Supply --run [new-owned-temp-fixture] or --child owned-fixture.");
            return args[0]=="--run" ? Parent(args[1]) : args[0]=="--child" ? Child(args[1]) : 2;
        }
        catch(Exception error) {var native=error as Win32Exception;Console.Error.WriteLine(error.GetType().Name+": "+error.Message+(native==null ? "" : " Win32="+native.NativeErrorCode));return 1;}
    }
}
