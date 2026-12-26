using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using CodexDock;

internal static class EnrollmentPipeProbe
{
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetTokenInformation(IntPtr token,int info,out int value,int size,out int returned);
    private static int Main(string[] args)
    {
        try
        {
            Guid nonce;
            if(args.Length!=3 || !Guid.TryParseExact(args[2],"N",out nonce)) throw new ArgumentException("Use --server or --client, a fresh channel name, and a fresh nonce.");
            var json=new JavaScriptSerializer();
            if(args[0]=="--server")
            {
                using(var pipe=LocalEnrollmentPipe.CreateServer(args[1],true))
                {
                    Console.WriteLine("Waiting for the local test client.");Console.Out.Flush();
                    var connection=pipe.WaitForConnectionAsync();
                    if(!connection.Wait(90000)) throw new TimeoutException("No test client connected.");
                    var peer=LocalEnrollmentPipe.PeerProcessId(pipe,true);
                    var input=json.Deserialize<Dictionary<string,object>>(EnrollmentFrame.Read(pipe,5000));
                    if(Convert.ToString(input["nonce"])!=args[2] || Convert.ToInt32(input["pid"])!=peer || Convert.ToInt64(input["birth"])!=Native.ProcessStartedUtcTicks(peer)) throw new Exception("The test client identity did not match.");
                    EnrollmentFrame.Write(pipe,json.Serialize(new {ok=true,nonce=args[2],serverPid=Process.GetCurrentProcess().Id}),5000);
                    Console.WriteLine(json.Serialize(new {connected=true,clientPid=peer,appContainer=Convert.ToInt32(input["appContainer"]),identityVerified=true}));
                }
                return 0;
            }
            if(args[0]!="--client") throw new ArgumentException("Unknown pipe test mode.");
            int appContainer,returned;
            using(var identity=WindowsIdentity.GetCurrent())
                if(!GetTokenInformation(identity.Token,29,out appContainer,4,out returned)) throw new Exception("The test token could not be inspected.");
            using(var pipe=LocalEnrollmentPipe.Connect(args[1],5000))
            {
                var server=LocalEnrollmentPipe.PeerProcessId(pipe,false);
                using(var own=Process.GetCurrentProcess())
                    EnrollmentFrame.Write(pipe,json.Serialize(new {nonce=args[2],pid=own.Id,birth=own.StartTime.ToUniversalTime().Ticks,appContainer=appContainer}),5000);
                var output=json.Deserialize<Dictionary<string,object>>(EnrollmentFrame.Read(pipe,5000));
                if(!Convert.ToBoolean(output["ok"]) || Convert.ToString(output["nonce"])!=args[2] || Convert.ToInt32(output["serverPid"])!=server) throw new Exception("The broker response did not match.");
                Console.WriteLine(json.Serialize(new {connected=true,appContainer=appContainer,serverPid=server,identityVerified=true}));
            }
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
}
