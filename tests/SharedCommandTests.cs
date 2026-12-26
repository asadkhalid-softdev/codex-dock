using System;
using System.Diagnostics;
using CodexDock;

internal static class SharedCommandTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    public static int Run()
    {
        checks=0;
        using(var own=Process.GetCurrentProcess())
        {
            var id=Guid.NewGuid().ToString("N");var birth=own.StartTime.ToUniversalTime().Ticks;
            var source="using namespace System.Text\nWrite-Output 'ä雪 and apostrophe '' and newline'";
            long handle;int length;string digest;
            using(var buffer=new SharedCommandBuffer(id,source))
            {
                length=buffer.ByteLength;digest=buffer.Digest;handle=buffer.ShareWith(own.Id,birth);
                Throws(()=>buffer.ShareWith(own.Id,birth+1),"Command transfer rejects a reused holder PID");
            }
            Assert(SharedCommandBuffer.ReadOwned(handle,length,id,digest)==source,"Read-only anonymous transfer survives creator disposal and preserves source bytes");
            using(var buffer=new SharedCommandBuffer(id,source))
            {
                handle=buffer.ShareWith(own.Id,birth);
                Throws(()=>SharedCommandBuffer.ReadOwned(handle,buffer.ByteLength,Guid.NewGuid().ToString("N"),buffer.Digest),"A command buffer cannot be consumed by another reservation");
                handle=buffer.ShareWith(own.Id,birth);
                Throws(()=>SharedCommandBuffer.ReadOwned(handle,buffer.ByteLength,id,new string('0',64)),"A command buffer rejects changed source bytes or digest");
            }
            using(var empty=new SharedCommandBuffer(id,""))
                Assert(SharedCommandBuffer.ReadOwned(empty.ShareWith(own.Id,birth),0,id,empty.Digest)=="","Empty commands retain a valid transfer header");
        }
        return checks;
    }
}
