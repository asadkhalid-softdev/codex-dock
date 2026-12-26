using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    internal sealed class ProviderStateLease : IDisposable
    {
        private readonly List<SafeFileHandle> handles;
        public readonly ProviderStateRegistration Registration;
        internal ProviderStateLease(List<SafeFileHandle> handles,ProviderStateRegistration registration)
        {this.handles=handles;Registration=registration.Copy();}
        public void Dispose() {foreach(var handle in handles) handle.Dispose();}
    }

    // Permission/identity primitive for owned state, not path confinement.
    // Filesystem aliases and provider work still require their own policy.
    internal static class ProviderStateAccess
    {
        [StructLayout(LayoutKind.Sequential)] private struct Attributes {public int Size;public IntPtr Descriptor;public int Inherit;}
        [StructLayout(LayoutKind.Sequential)] private struct Information
        {public uint Attributes;public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool CreateDirectory(string path,ref Attributes attributes);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeFileHandle CreateFile(string path,uint access,uint sharing,IntPtr security,uint creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetFileInformationByHandle(SafeFileHandle file,out Information information);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool GetVolumeInformation(string root,StringBuilder name,int nameSize,out uint serial,out uint component,out uint flags,StringBuilder filesystem,int filesystemSize);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text,uint version,out IntPtr descriptor,out uint bytes);
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetSecurityDescriptorSacl(IntPtr descriptor,out bool present,out IntPtr sacl,out bool defaulted);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] private static extern uint SetNamedSecurityInfo(string path,int type,uint information,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] private static extern uint GetNamedSecurityInfo(string path,int type,uint information,out IntPtr owner,out IntPtr group,out IntPtr dacl,out IntPtr sacl,out IntPtr descriptor);
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetAce(IntPtr acl,int index,out IntPtr ace);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        private static void Require(bool value,string message) {if(!value) throw new Win32Exception(Marshal.GetLastWin32Error(),message);}
        private static string PathFor(string registryRoot,ProviderStateRegistration value)
        {
            if(!ProviderStatePolicy.Valid(value) || value.OwnerSid!=WindowsIdentity.GetCurrent().User.Value) throw new IOException("Provider state registration or Windows owner changed.");
            var expected=Path.GetFullPath(Path.Combine(registryRoot,"provider-state",value.Account,value.Generation,"state")).TrimEnd('\\')+"\\";
            if(!String.Equals(expected,value.Root,StringComparison.OrdinalIgnoreCase)) throw new IOException("Provider state is outside its registered namespace.");
            var filesystem=new StringBuilder(32);uint serial,component,flags;
            Require(GetVolumeInformation(Path.GetPathRoot(expected),null,0,out serial,out component,out flags,filesystem,filesystem.Capacity),"Cannot establish provider state volume.");
            if(filesystem.ToString()!="NTFS") throw new IOException("Provider state currently requires a local NTFS volume.");
            return expected.TrimEnd('\\');
        }
        private static void Ordinary(string path)
        {
            var attributes=File.GetAttributes(path);
            if((attributes&FileAttributes.Directory)==0 || (attributes&FileAttributes.ReparsePoint)!=0 ||
                !String.Equals(Native.CanonicalDirectory(path),Path.GetFullPath(path).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Provider state ancestors must be ordinary physical directories.");
        }
        private static void CreateNew(string path,DirectorySecurity permissions)
        {
            var bytes=permissions==null ? null : permissions.GetSecurityDescriptorBinaryForm();var descriptor=IntPtr.Zero;
            try
            {
                if(bytes!=null) {descriptor=Marshal.AllocHGlobal(bytes.Length);Marshal.Copy(bytes,0,descriptor,bytes.Length);}
                var attributes=new Attributes {Size=Marshal.SizeOf(typeof(Attributes)),Descriptor=descriptor};
                Require(CreateDirectory(path,ref attributes),"Provider state creation refused an existing or unavailable directory.");
            }
            finally {if(descriptor!=IntPtr.Zero) Marshal.FreeHGlobal(descriptor);}
        }
        private static void Low(string path)
        {
            IntPtr descriptor;uint bytes;Require(ConvertStringSecurityDescriptorToSecurityDescriptor("S:(ML;OICI;NW;;;LW)",1,out descriptor,out bytes),"Cannot prepare provider state integrity label.");
            try
            {
                bool present,defaulted;IntPtr sacl;Require(GetSecurityDescriptorSacl(descriptor,out present,out sacl,out defaulted) && present,"Provider state integrity label is unavailable.");
                var error=SetNamedSecurityInfo(path,1,0x10,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,sacl);
                if(error!=0) throw new Win32Exception((int)error,"Cannot label newly owned provider state.");
            }
            finally {LocalFree(descriptor);}
        }
        private static void VerifyPermissions(string path,ProviderStateRegistration value)
        {
            var permissions=Directory.GetAccessControl(path,AccessControlSections.Access|AccessControlSections.Owner);
            var rules=permissions.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
            var allowed=new[]{value.OwnerSid,"S-1-5-18",value.RestrictingSid};
            if(!permissions.AreAccessRulesProtected || permissions.GetOwner(typeof(SecurityIdentifier)).Value!=value.OwnerSid || rules.Length!=3 ||
                rules.Any(r=>r.IsInherited || r.AccessControlType!=AccessControlType.Allow || r.FileSystemRights!=FileSystemRights.FullControl ||
                    r.InheritanceFlags!=(InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit) || r.PropagationFlags!=PropagationFlags.None) ||
                !new HashSet<string>(rules.Select(r=>r.IdentityReference.Value)).SetEquals(allowed)) throw new IOException("Provider state permissions changed. They were not repaired automatically.");
            IntPtr owner,group,dacl,sacl,descriptor;
            var error=GetNamedSecurityInfo(path,1,0x10,out owner,out group,out dacl,out sacl,out descriptor);
            if(error!=0) throw new Win32Exception((int)error,"Cannot inspect provider state integrity.");
            try
            {
                if(sacl==IntPtr.Zero || (ushort)Marshal.ReadInt16(sacl,4)!=1) throw new IOException("Provider state mandatory label is missing or changed.");
                IntPtr ace;Require(GetAce(sacl,0,out ace),"Cannot inspect provider state mandatory ACE.");
                if(Marshal.ReadByte(ace)!=0x11 || Marshal.ReadByte(ace,1)!=3 || (ushort)Marshal.ReadInt16(ace,2)!=20 || Marshal.ReadInt32(ace,4)!=1 ||
                    new SecurityIdentifier(IntPtr.Add(ace,8)).Value!="S-1-16-4096") throw new IOException("Provider state mandatory label is not the registered inheritable low policy.");
            }
            finally {LocalFree(descriptor);}
        }
        internal static string Create(string registryRoot,ProviderStateRegistration value)
        {
            var path=PathFor(registryRoot,value);
            if(value.Phase!="preparing") throw new IOException("Only a newly reserved provider namespace may be prepared.");
            var providerRoot=Path.Combine(registryRoot,"provider-state");var accountRoot=Path.Combine(providerRoot,value.Account);
            Ordinary(registryRoot);
            foreach(var parent in new[]{providerRoot,accountRoot})
            {
                if(!Directory.Exists(parent)) CreateNew(parent,null);
                Ordinary(parent);
            }
            CreateNew(Path.GetDirectoryName(path),null); // Never adopt an existing generation.
            var permissions=new DirectorySecurity();permissions.SetAccessRuleProtection(true,false);
            permissions.SetOwner(new SecurityIdentifier(value.OwnerSid));
            foreach(var sid in new[]{value.OwnerSid,"S-1-5-18",value.RestrictingSid}) permissions.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid),FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            CreateNew(path,permissions);Low(path);VerifyPermissions(path,value);
            using(var handle=Pin(path)) return Identity(handle);
        }
        private static SafeFileHandle Pin(string path)
        {
            // Deny deletion/rename of this directory for the lease lifetime.
            // Metadata-only access does not participate in every Windows
            // sharing check. Request actual read access so deny-delete applies.
            var handle=CreateFile(path,0x80000000,3,IntPtr.Zero,3,0x02000000|0x00200000,IntPtr.Zero);
            if(handle.IsInvalid) {handle.Dispose();throw new Win32Exception(Marshal.GetLastWin32Error(),"Provider state directory cannot be pinned.");}
            try {Ordinary(path);Identity(handle);return handle;}catch {handle.Dispose();throw;}
        }
        private static string Identity(SafeFileHandle handle)
        {
            Information information;Require(GetFileInformationByHandle(handle,out information),"Cannot identify provider state directory.");
            if((information.Attributes&0x410)!=0x10) throw new IOException("Provider state handle is not an ordinary directory.");
            return information.Volume.ToString("x8")+":"+information.IndexHigh.ToString("x8")+information.IndexLow.ToString("x8");
        }
        internal static ProviderStateLease Acquire(string registryRoot,ProviderStateRegistration value)
        {
            var path=PathFor(registryRoot,value);
            if(value.Phase!="ready") throw new IOException("Provider state preparation was interrupted. Its reservation remains intact.");
            var handles=new List<SafeFileHandle>();
            try
            {
                foreach(var directory in new[]{registryRoot,Path.Combine(registryRoot,"provider-state"),Path.Combine(registryRoot,"provider-state",value.Account),Path.GetDirectoryName(path),path}) handles.Add(Pin(directory));
                if(Identity(handles.Last())!=value.DirectoryIdentity) throw new IOException("Provider state directory object changed. Its reservation remains intact.");
                VerifyPermissions(path,value);
                return new ProviderStateLease(handles,value);
            }
            catch {foreach(var handle in handles) handle.Dispose();throw;}
        }
    }

    // Dormant until the real profile launch path supplies its immutable source
    // binding. Callers must keep an acquired lease through provider lifetime.
    internal sealed class ProviderStateStore
    {
        private readonly ProfileStore profiles;
        private readonly OwnershipCoordinator coordinator;
        internal ProviderStateStore(ProfileStore profiles)
        {if(profiles==null) throw new ArgumentNullException("profiles");this.profiles=profiles;coordinator=new OwnershipCoordinator(profiles.Root);}
        private void Profile(string account)
        {if(!profiles.Read().Any(p=>p.Id==account)) throw new IOException("Provider state requires an existing registered account profile.");}
        internal ProviderStateRegistration Prepare(string account)
        {
            Profile(account);bool created;var value=coordinator.ReserveProviderState(account,out created);
            if(created)
            {
                var identity=ProviderStateAccess.Create(profiles.Root,value);
                value=coordinator.CompleteProviderState(value,identity);
            }
            using(ProviderStateAccess.Acquire(profiles.Root,value)) return value.Copy();
        }
        internal ProviderStateLease Acquire(string account)
        {
            Profile(account);var value=coordinator.Read().ProviderStates.SingleOrDefault(v=>v.Account==account);
            if(value==null) throw new IOException("Provider state has not been explicitly prepared for this profile.");
            return ProviderStateAccess.Acquire(profiles.Root,value);
        }
    }
}
