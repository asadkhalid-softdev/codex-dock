using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessOutputMuxTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static HarnessActivity Initialized()
    {var activity=new HarnessActivity();activity.Observe(true,"{\"id\":1,\"method\":\"initialize\"}");activity.Observe(false,"{\"id\":1,\"result\":{}}");return activity;}
    public static int Run()
    {
        checks=0;
        var native=Encoding.UTF8.GetBytes("{\"method\":\"note\",\"params\":{\"text\":\"é漢🙂\"}}\r\n");
        var local=Encoding.UTF8.GetBytes("{\"id\":2,\"error\":{\"code\":-32000,\"message\":\"blocked\"}}\n");
        using(var target=new MemoryStream())
        {
            var mux=new HarnessOutputMux(target);var split=Array.IndexOf(native,(byte)0xc3)+1;
            mux.Native(new ArraySegment<byte>(native,0,split)).GetAwaiter().GetResult();
            var denial=mux.Local(local);
            Assert(!denial.IsCompleted,"A local denial waits while a native record is split inside a UTF-8 character");
            mux.Native(new ArraySegment<byte>(native,split,native.Length-split)).GetAwaiter().GetResult();denial.GetAwaiter().GetResult();
            Assert(target.ToArray().SequenceEqual(native.Concat(local)),"Local responses appear between complete native records without rewriting either byte sequence");
            mux.CompleteNative();Throws(()=>mux.Local(local).GetAwaiter().GetResult(),"A closed native stream cannot acquire appended synthetic replies");
        }
        using(var target=new MemoryStream())
        {
            var mux=new HarnessOutputMux(target);var prefix=Encoding.UTF8.GetBytes("{\"id\":9,\"result\":");
            mux.Native(new ArraySegment<byte>(prefix)).GetAwaiter().GetResult();var pending=mux.Local(local);mux.CompleteNative();
            Throws(()=>pending.GetAwaiter().GetResult(),"Native EOF releases waiting writers with an error instead of appending to a partial record");
            Assert(target.ToArray().SequenceEqual(prefix),"Incomplete native output remains byte-for-byte unchanged on close");
        }
        var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;var state=Initialized();
        state.Observe(false,"{\"id\":55,\"method\":\"item/commandExecution/requestApproval\",\"params\":{\"threadId\":\"thread\",\"turnId\":\"turn\"}}");
        var approval="  {\"id\":55,\"result\":{\"decision\":\"accept\"}}\r\n";
        var inputBytes=Encoding.UTF8.GetBytes("{\"id\":\"blocked\",\"method\":\"turn/start\",\"params\":{\"threadId\":\"thread\",\"input\":[{\"type\":\"text\",\"text\":\"PRIVATE_PROMPT\"}]}}\n"+approval);
        using(var input=new MemoryStream(inputBytes)) using(var output=new MemoryStream()) using(var error=new MemoryStream())
        {
            var gate=new HarnessFrontendGate("alpha",state,request=>{throw new IOException("Coordinator unavailable");},thread=>@"C:\workspace");
            var code=HarnessRelay.Run(new ProcessStartInfo(executable,"--relay-backend"),input,output,error,state,admission:gate);
            var text=Encoding.UTF8.GetString(output.ToArray());var records=text.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries)
                .Select(line=>new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(line)).ToArray();
            Assert(code==23 && records.Length==2 && records.Any(record=>Object.Equals(record["id"],"blocked") && record.ContainsKey("error")),
                "A real subprocess relay preserves native exit status while producing one local admission error");
            Assert(text.Contains(approval) && !text.Contains("PRIVATE_PROMPT") && records.Any(record=>Object.Equals(record["id"],55) && record.ContainsKey("result")),
                "A denied start never reaches the subprocess, while an existing approval reply still reaches it unchanged");
            Assert(Encoding.UTF8.GetString(error.ToArray())=="NATIVE_STDERR_UNCHANGED\r\n","The gated path leaves native stderr unchanged");
        }
        var otherState=Initialized();var otherGate=new HarnessFrontendGate("alpha",otherState,request=>null,thread=>null);
        Throws(()=>HarnessRelay.Run(new ProcessStartInfo("not-launched.exe"),Stream.Null,Stream.Null,Stream.Null,Initialized(),admission:otherGate),
            "A gate bound to another activity observer is rejected before starting a process");
        return checks;
    }
}
