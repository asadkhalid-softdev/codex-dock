using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using CodexDock;

internal static class EnrollmentPipeTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    public static int Run()
    {
        checks=0;
        Throws(()=>LocalEnrollmentPipe.CreateServer("unexpected\\path"),"Enrollment pipe rejects arbitrary paths");
        var name="CodexDock.Enrollment."+Guid.NewGuid().ToString("N");
        using(var server=LocalEnrollmentPipe.CreateServer(name))
        {
            Throws(()=>{using(var duplicate=LocalEnrollmentPipe.CreateServer(name)) {}},"A second process cannot replace the first pipe instance");
            var pending=server.WaitForConnectionAsync();
            using(var client=LocalEnrollmentPipe.Connect(name,1000))
            {
                if(!pending.Wait(1000)) throw new Exception("Pipe fixture did not connect.");
                var own=Process.GetCurrentProcess().Id;
                Assert(LocalEnrollmentPipe.PeerProcessId(server,true)==own && LocalEnrollmentPipe.PeerProcessId(client,false)==own,"Pipe peers are identified by Windows, not the payload");
                var payload=new string('x',100000)+"ä雪";
                var sending=Task.Run(()=>EnrollmentFrame.Write(client,payload,3000));
                Assert(EnrollmentFrame.Read(server,3000)==payload,"Framing preserves a large UTF-8 payload across partial pipe reads");sending.GetAwaiter().GetResult();
                EnrollmentFrame.Write(server,"reply",1000);Assert(EnrollmentFrame.Read(client,1000)=="reply","Host pipe supports a response");
                Throws(()=>EnrollmentFrame.Read(server,100),"A silent connected peer cannot block the broker indefinitely");
            }
        }
        using(var shortFrame=new MemoryStream(new byte[]{1,0,0,0})) Throws(()=>EnrollmentFrame.Read(shortFrame,1000),"Truncated frames are rejected");
        using(var hugeFrame=new MemoryStream(BitConverter.GetBytes(Int32.MaxValue))) Throws(()=>EnrollmentFrame.Read(hugeFrame,1000),"Oversized frames are rejected before allocation");
        using(var invalidUtf8=new MemoryStream(new byte[]{1,0,0,0,255})) Throws(()=>EnrollmentFrame.Read(invalidUtf8,1000),"Invalid UTF-8 is rejected");
        return checks;
    }
}
