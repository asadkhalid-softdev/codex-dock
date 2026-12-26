using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    // Local host-component IPC. The real AppContainer could not connect in a
    // probe; sandbox helpers must use a separately validated transport.
    internal static class LocalEnrollmentPipe
    {
        [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes
        {public int Length;public IntPtr Descriptor;public int Inherit;}
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text,uint revision,out IntPtr descriptor,out uint size);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafePipeHandle CreateNamedPipe(string name,uint access,uint mode,uint maximum,uint outputSize,uint inputSize,uint timeout,ref SecurityAttributes security);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
        private static string PipeName(string name)
        {
            var prefix=name!=null && name.StartsWith("CodexDock.Harness.",StringComparison.Ordinal) ? "CodexDock.Harness." : "CodexDock.Enrollment.";Guid id;
            if(name==null || !name.StartsWith(prefix,StringComparison.Ordinal) || !Guid.TryParseExact(name.Substring(prefix.Length),"N",out id)) throw new ArgumentException("Invalid local channel name.");
            return @"LOCAL\"+name;
        }
        public static NamedPipeServerStream CreateServer(string name,bool appContainerProbe=false)
        {
            var path=@"\\.\pipe\"+PipeName(name);
            string sid;using(var identity=WindowsIdentity.GetCurrent()) sid=identity.User.Value;
            IntPtr descriptor;uint bytes;
            // Production admits only the current user. The optional low-label
            // AppContainer grant exists solely to reproduce the failed probe.
            var descriptorText="D:P(A;;GA;;;"+sid+")"+(appContainerProbe ? "(A;;GRGW;;;AC)S:(ML;;NW;;;LW)" : "");
            if(!ConvertStringSecurityDescriptorToSecurityDescriptor(descriptorText,1,out descriptor,out bytes))
                throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot describe the local enrollment channel.");
            try
            {
                var security=new SecurityAttributes {Length=Marshal.SizeOf(typeof(SecurityAttributes)),Descriptor=descriptor};
                // DUPLEX | OVERLAPPED | FIRST_PIPE_INSTANCE; byte mode,
                // PIPE_REJECT_REMOTE_CLIENTS; one handshake at a time.
                var handle=CreateNamedPipe(path,3|0x40000000|0x00080000,8,1,4096,4096,0,ref security);
                if(handle.IsInvalid) {var error=Marshal.GetLastWin32Error();handle.Dispose();throw new Win32Exception(error,"Cannot open the local enrollment channel.");}
                try {return new NamedPipeServerStream(PipeDirection.InOut,true,false,handle);}
                catch {handle.Dispose();throw;}
            }
            finally {LocalFree(descriptor);}
        }
        public static NamedPipeClientStream Connect(string name,int milliseconds)
        {
            if(milliseconds<1 || milliseconds>30000) throw new ArgumentOutOfRangeException("milliseconds");
            var pipe=new NamedPipeClientStream(".",PipeName(name),PipeDirection.InOut,PipeOptions.Asynchronous);
            try {pipe.Connect(milliseconds);return pipe;}catch {pipe.Dispose();throw;}
        }
        public static int PeerProcessId(PipeStream pipe,bool serverSide)
        {
            uint pid;
            var success=serverSide ? GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid) : GetNamedPipeServerProcessId(pipe.SafePipeHandle,out pid);
            if(!success || pid==0 || pid>Int32.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot establish the enrollment peer identity.");
            return (int)pid;
        }
    }

    internal static class EnrollmentFrame
    {
        private const int Maximum=16*1024*1024;
        private static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        private static async Task ReadExactly(Stream stream,byte[] buffer)
        {
            var offset=0;
            while(offset<buffer.Length) {var read=await stream.ReadAsync(buffer,offset,buffer.Length-offset).ConfigureAwait(false);if(read==0) throw new EndOfStreamException("The enrollment peer disconnected.");offset+=read;}
        }
        private static async Task<string> ReadAsync(Stream stream,int maximum)
        {
            var header=new byte[4];await ReadExactly(stream,header).ConfigureAwait(false);
            var length=BitConverter.ToInt32(header,0);
            if(length<1 || length>maximum) throw new IOException("Invalid enrollment frame size.");
            var data=new byte[length];await ReadExactly(stream,data).ConfigureAwait(false);return Utf8.GetString(data);
        }
        private static async Task WriteAsync(Stream stream,string text)
        {
            var data=Utf8.GetBytes(text);
            if(data.Length<1 || data.Length>Maximum) throw new IOException("Enrollment data is too large.");
            var header=BitConverter.GetBytes(data.Length);
            await stream.WriteAsync(header,0,header.Length).ConfigureAwait(false);
            await stream.WriteAsync(data,0,data.Length).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
        }
        public static T Within<T>(Task<T> operation,Stream stream,int milliseconds)
        {
            if(milliseconds<1 || milliseconds>30000) throw new ArgumentOutOfRangeException("milliseconds");
            if(Task.WhenAny(operation,Task.Delay(milliseconds)).GetAwaiter().GetResult()!=operation)
            {
                stream.Dispose();
                operation.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException("The enrollment peer did not respond in time.");
            }
            return operation.GetAwaiter().GetResult();
        }
        private static async Task<bool> SendAsync(Stream stream,string text) {await WriteAsync(stream,text).ConfigureAwait(false);return true;}
        public static string Read(Stream stream,int milliseconds,int maximum=Maximum)
        {if(maximum<1 || maximum>Maximum) throw new ArgumentOutOfRangeException("maximum");return Within(ReadAsync(stream,maximum),stream,milliseconds);}
        public static void Write(Stream stream,string text,int milliseconds) {Within(SendAsync(stream,text),stream,milliseconds);}
    }
}
