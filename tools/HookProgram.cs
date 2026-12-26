using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.IO;
using System.Text;
using CodexDock;

internal static class HookProgram
{
    private static int Main(string[] args)
    {
        string hook=null;
        try
        {
            var json=new JavaScriptSerializer {MaxJsonLength=16*1024*1024};
            var input=json.Deserialize<Dictionary<string,object>>(new StreamReader(Console.OpenStandardInput(),Encoding.UTF8).ReadToEnd());
            if(input==null) throw new ArgumentException("No lifecycle input was supplied.");
            hook=HookDispatcher.Field(input,"hook_event_name");
            if(args.Length==3 && args[2]=="--broker")
            {Console.WriteLine(CommandBrokerClient.Send(args[0],args[1],input));return 0;}
            if(args.Length==4 && args[2]=="--fixture")
            {
                var cwd=HookDispatcher.Field(input,"cwd");
                if(!String.Equals(Native.CanonicalDirectory(cwd),Native.CanonicalDirectory(args[3]),StringComparison.OrdinalIgnoreCase))
                {Console.WriteLine("{}");return 0;}
                Console.WriteLine(CommandBrokerClient.Send(args[0],args[1],input));return 0;
            }
            if(args.Length!=2) throw new ArgumentException("Invalid checkout-protection registration.");
            var registry=new ProfileStore(args[0]);
            var profile=registry.Read().SingleOrDefault(p=>p.Id==args[1]);
            if(profile==null) throw new ArgumentException("This account profile is not registered in Codex Dock.");
            var coordinator=new OwnershipCoordinator(args[0]);
            HookDispatcher.Handle(profile.Id,input,coordinator,()=>coordinator.RequireTracking(profile));
            Console.WriteLine("{}"); return 0;
        }
        catch(Exception error)
        {
            // Metadata only: do not log the prompt, tool input/output, or credentials.
            var reason="Codex Dock: "+error.Message;
            if(hook=="UserPromptSubmit" || hook=="PreToolUse" || hook=="PermissionRequest" || hook==null)
            { Console.WriteLine(HookDispatcher.Block(hook,reason)); Console.Error.WriteLine(reason); return hook==null ? 2 : 0; }
            // A failed completion update leaves existing activity in the ledger.
            // Do not block Stop and force an unintended model continuation.
            Console.Error.WriteLine(reason); Console.WriteLine("{}"); return 0;
        }
    }
}
