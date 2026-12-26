using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace CodexDock
{
    // Exactly one native producer; local denial writers may be concurrent.
    // Native output is streamed, with the lock retained through its newline.
    // No native record is buffered or rewritten to insert a local response.
    internal sealed class HarnessOutputMux
    {
        private readonly Stream output;
        private readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
        private bool nativeOwnsRecord;
        private volatile bool nativeClosed;
        public HarnessOutputMux(Stream output) {if(output==null) throw new ArgumentNullException("output");this.output=output;}
        private void ReleaseNative()
        {if(nativeOwnsRecord) {nativeOwnsRecord=false;gate.Release();}}
        internal async Task Native(ArraySegment<byte> bytes)
        {
            try
            {
                for(var position=bytes.Offset;position<bytes.Offset+bytes.Count;)
                {
                    if(!nativeOwnsRecord) {await gate.WaitAsync().ConfigureAwait(false);nativeOwnsRecord=true;}
                    if(nativeClosed) throw new IOException("Native output has closed.");
                    var newline=Array.IndexOf(bytes.Array,(byte)10,position,bytes.Offset+bytes.Count-position);
                    var end=newline<0 ? bytes.Offset+bytes.Count : newline+1;
                    await output.WriteAsync(bytes.Array,position,end-position).ConfigureAwait(false);
                    await output.FlushAsync().ConfigureAwait(false);position=end;
                    if(newline>=0) ReleaseNative();
                }
            }
            catch {CompleteNative();throw;}
        }
        internal async Task Local(byte[] bytes)
        {
            if(bytes==null || bytes.Length==0 || bytes[bytes.Length-1]!=10 || Array.IndexOf(bytes,(byte)10,0,bytes.Length-1)>=0)
                throw new ArgumentException("A local response must contain one complete record.");
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if(nativeClosed) throw new IOException("Native output has closed; no response can be appended.");
                await output.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);await output.FlushAsync().ConfigureAwait(false);
            }
            finally {gate.Release();}
        }
        internal void CompleteNative() {nativeClosed=true;ReleaseNative();}
    }
}
