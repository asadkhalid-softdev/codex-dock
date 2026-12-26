using System;
using System.ComponentModel;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    internal sealed class ReceivedMappingHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ReceivedMappingHandle(long value) : base(true) {SetHandle(new IntPtr(value));}
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr value);
        protected override bool ReleaseHandle() {return CloseHandle(handle);}
    }
    // Anonymous read-only transfer into one verified helper process. A reply
    // file can carry the handle value and length without storing source text.
    internal sealed class SharedCommandBuffer : IDisposable
    {
        private const int HeaderSize=24,Maximum=16*1024*1024,Magic=0x314b4443;
        private static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool DuplicateHandle(IntPtr source,SafeMemoryMappedFileHandle value,IntPtr target,out IntPtr copied,uint access,bool inherit,uint options);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern IntPtr MapViewOfFile(ReceivedMappingHandle mapping,uint access,uint high,uint low,UIntPtr size);
        [DllImport("kernel32.dll")] private static extern bool UnmapViewOfFile(IntPtr view);
        private readonly MemoryMappedFile mapping;
        public readonly int ByteLength;
        public readonly string Digest;
        public static string Hash(string command)
        {
            using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Utf8.GetBytes(command))).Replace("-","").ToLowerInvariant();
        }
        public SharedCommandBuffer(string ticket,string command)
        {
            Guid id;if(!Guid.TryParseExact(ticket,"N",out id) || command==null) throw new ArgumentException("Invalid command transfer.");
            var data=Utf8.GetBytes(command);ByteLength=data.Length;
            if(ByteLength>Maximum) throw new IOException("Command transfer is too large.");
            Digest=Hash(command);
            mapping=MemoryMappedFile.CreateNew(null,HeaderSize+ByteLength,MemoryMappedFileAccess.ReadWrite);
            try
            {
                using(var writer=mapping.CreateViewAccessor(0,HeaderSize+ByteLength,MemoryMappedFileAccess.Write))
                {writer.Write(0,Magic);writer.Write(4,ByteLength);writer.WriteArray(8,id.ToByteArray(),0,16);if(data.Length>0) writer.WriteArray(HeaderSize,data,0,data.Length);}
            }
            catch {mapping.Dispose();throw;}
        }
        public long ShareWith(int pid,long birth)
        {
            using(var target=ProcessGroup.OpenVerifiedHolder(pid,birth))
            {
                IntPtr value;
                // FILE_MAP_READ, not DUPLICATE_SAME_ACCESS: the recipient cannot
                // alter source bytes after the broker has checked their digest.
                if(!DuplicateHandle(GetCurrentProcess(),mapping.SafeMemoryMappedFileHandle,target.DangerousGetHandle(),out value,4,false,0)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot share the enrolled command with its helper.");
                return value.ToInt64();
            }
        }
        public static string ReadOwned(long rawHandle,int length,string ticket,string expectedDigest)
        {
            Guid id;
            if(rawHandle<=0 || length<0 || length>Maximum || !Guid.TryParseExact(ticket,"N",out id) || expectedDigest==null || expectedDigest.Length!=64) throw new ArgumentException("Invalid command transfer descriptor.");
            using(var owned=new ReceivedMappingHandle(rawHandle))
            {
                var view=MapViewOfFile(owned,4,0,0,new UIntPtr((uint)(HeaderSize+length)));
                if(view==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot read the enrolled command.");
                try
                {
                    if(Marshal.ReadInt32(view)!=Magic || Marshal.ReadInt32(view,4)!=length) throw new IOException("The command transfer header does not match.");
                    var identifier=new byte[16];Marshal.Copy(IntPtr.Add(view,8),identifier,0,16);
                    if(new Guid(identifier)!=id) throw new IOException("The command transfer belongs to a different reservation.");
                    var data=new byte[length];Marshal.Copy(IntPtr.Add(view,HeaderSize),data,0,length);
                    var command=Utf8.GetString(data);
                    if(Hash(command)!=expectedDigest) throw new IOException("The enrolled command digest does not match.");
                    return command;
                }
                finally {UnmapViewOfFile(view);}
            }
        }
        public void Dispose() {mapping.Dispose();}
    }
}
